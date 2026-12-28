using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Naming;
using GpuBenchRunner.Core.Steps;

namespace GpuBenchRunner.Core.Jobs;

public enum JobOutcome
{
    /// <summary>Every step finished and the PNGs were moved into the synced folder.</summary>
    Passed,

    /// <summary>A step crashed or failed; nothing was moved.</summary>
    Failed,

    /// <summary>The temperature watchdog stopped the job; nothing was moved.</summary>
    Aborted,

    /// <summary>The operator cancelled the job (Cancel, or closing the app); nothing was moved or written.</summary>
    Cancelled,
}

/// <summary>What one planned step did, for the inventory sheet.</summary>
public enum StepResult
{
    /// <summary>Not reached (skipped after an earlier failure) or its output path could not be prepared.</summary>
    NotRun,

    /// <summary>Finished and captured, with no failed check.</summary>
    Passed,

    /// <summary>Crashed, failed, was running when the job was aborted, or finished with a failed check (OCCT VRAM errors).</summary>
    Failed,
}

public sealed record JobResult(JobOutcome Outcome, string Message, IReadOnlyList<string> SavedFiles)
{
    /// <summary>Each planned step's result by step id, in run order.</summary>
    public IReadOnlyDictionary<string, StepResult> Steps { get; init; } = new Dictionary<string, StepResult>();
}

/// <summary>A step paired with its config, in run order.</summary>
public sealed record PlannedStep(IBenchmarkStep Step, StepConfig Config);

/// <summary>
/// A step that passed in a failed job, carried into its rerun: its PNG stays in staging and is moved with the rerun's,
/// and its result counts as the rerun's. <paramref name="Context"/> is the one it ran with, so its file keeps the name it
/// was saved under when the step's settings change before the rerun.
/// </summary>
public sealed record CarriedStep(PlannedStep Planned, StepResult Result, StepContext Context);

/// <summary>
/// Runs the checked steps one after another. Each step captures into a staging folder; only when all of them
/// finish are the PNGs moved to their final paths in the synced folder. A crash, failure or abort stops the job,
/// skips the remaining steps and moves nothing. <see cref="IBenchmarkStep.CloseAsync"/> always runs.
/// </summary>
public sealed class JobRunner
{
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(15);

    private readonly IReadOnlyList<PlannedStep> _steps;
    private readonly CardInfo _card;
    private readonly string _stagingRoot;
    private readonly IProgress<JobEvent>? _events;
    private readonly ICrashProbe? _probe;
    private readonly string? _diagnosticsFolder;
    private readonly IReadOnlyList<CarriedStep> _carried;
    private readonly CancellationTokenSource _abort = new();
    private readonly Dictionary<string, StepResult> _results = new(StringComparer.OrdinalIgnoreCase);
    private string? _abortReason;
    private bool _cancelled;

    public JobRunner(
        IReadOnlyList<PlannedStep> steps,
        CardInfo card,
        string stagingRoot,
        IProgress<JobEvent>? events = null,
        ICrashProbe? probe = null,
        string? diagnosticsFolder = null,
        IReadOnlyList<CarriedStep>? carried = null)
    {
        if (string.IsNullOrWhiteSpace(stagingRoot))
            throw new ArgumentException("Staging folder is empty.", nameof(stagingRoot));

        _steps = steps;
        _card = card;
        _stagingRoot = stagingRoot;
        _events = events;
        _probe = probe;
        _diagnosticsFolder = diagnosticsFolder;
        _carried = carried ?? [];
    }

    /// <summary>
    /// The steps of the last run that passed and kept their PNG in staging, to carry into a rerun of the others
    /// (<see cref="CanRerun"/>). Their step objects come along, so a step's own tidy-up after saving still runs.
    /// </summary>
    public IReadOnlyList<CarriedStep> Passed { get; private set; } = [];

    /// <summary>
    /// Whether <paramref name="result"/> may be rerun: a job that failed (a step crashed or failed), not one that was
    /// cancelled or aborted by the watchdog (an overheating card would likely fail again), and not one that passed.
    /// </summary>
    public static bool CanRerun(JobResult result) => result.Outcome == JobOutcome.Failed;

    /// <summary>
    /// Stops the running job because something went wrong (the temperature watchdog): the running step counts as
    /// failed. Safe to call from any thread.
    /// </summary>
    public void Abort(string reason) => Stop(reason, cancelled: false);

    /// <summary>
    /// Stops the running job at the operator's request (Cancel, closing the app): the job ends
    /// <see cref="JobOutcome.Cancelled"/> and its results are not written anywhere. Safe to call from any thread.
    /// </summary>
    public void Cancel(string reason) => Stop(reason, cancelled: true);

    private void Stop(string reason, bool cancelled)
    {
        if (_abortReason is null)
        {
            _abortReason = reason;
            _cancelled = cancelled;
        }

        try
        {
            _abort.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Job already over.
        }
    }

    public async Task<JobResult> RunAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _abort.Token);
        var token = linked.Token;

        var contexts = new List<(IBenchmarkStep Step, StepContext Context)>();
        if (_carried.Count == 0)
        {
            ClearStaging();
            Log(ConsoleLevel.Info, "job", $"Job started for {Describe(_card)}: {_steps.Count} step(s).");
        }
        else
        {
            // A rerun: the steps that passed keep the PNGs they left in staging.
            Log(ConsoleLevel.Info, "job",
                $"Rerun for {Describe(_card)}: {_steps.Count} step(s); kept from the last job: {string.Join(", ", _carried.Select(c => c.Planned.Config.DisplayName))}.");
            foreach (var carried in _carried)
            {
                contexts.Add((carried.Planned.Step, carried.Context));
                _results[carried.Planned.Config.Id] = carried.Result;
            }
        }

        JobResult? failure = null;
        foreach (var planned in _steps)
            _results[planned.Config.Id] = StepResult.NotRun;

        for (var i = 0; i < _steps.Count; i++)
        {
            var (step, config) = _steps[i];

            if (failure is not null)
            {
                SetState(config.Id, StepState.Skipped);
                Log(ConsoleLevel.Warning, config.Id, "Skipped.");
                continue;
            }

            StepContext context;
            try
            {
                context = new StepContext(_card, config, _stagingRoot, _events, _probe, _diagnosticsFolder);
            }
            catch (Exception ex) when (ex is ArgumentException or FileNameTemplateException)
            {
                // A config problem, not the card's: the step never ran, so its result stays NotRun.
                failure = Fail(config, "preparing the output path", ex);
                continue;
            }

            contexts.Add((step, context));
            var stepFailure = await RunStepAsync(step, context, token).ConfigureAwait(false);
            if (stepFailure is { Outcome: JobOutcome.Failed } && config.Optional)
            {
                // An optional step (the Game step) fails on its own: the other steps' screenshots are still saved.
                Log(ConsoleLevel.Warning, config.Id, $"{config.DisplayName} failed; the job goes on without its screenshot.");
                continue;
            }

            failure = stepFailure;
        }

        var result = failure ?? MoveToFinal(contexts);
        if (failure is not null)
            Log(ConsoleLevel.Error, "job", $"{failure.Message} Nothing was moved to the synced folder.");

        // What a rerun could keep: the steps whose PNG is still in staging and that passed (carried ones included).
        var planOrder = _carried.Select(c => c.Planned).Concat(_steps).ToList();
        Passed = failure is null
            ? []
            : planOrder
                .Where(p => _results[p.Config.Id] == StepResult.Passed)
                .SelectMany(p => contexts
                    .Where(c => c.Context.Config == p.Config && File.Exists(c.Context.OutputPath))
                    .Take(1)
                    .Select(c => new CarriedStep(p, StepResult.Passed, c.Context)))
                .ToList();
        return result with { Steps = planOrder.ToDictionary(s => s.Config.Id, s => _results[s.Config.Id], StringComparer.OrdinalIgnoreCase) };
    }

    private async Task<JobResult?> RunStepAsync(IBenchmarkStep step, StepContext context, CancellationToken token)
    {
        var config = context.Config;
        var phase = "launching";
        SetState(config.Id, StepState.Running);
        Log(ConsoleLevel.Info, config.Id, $"{config.DisplayName}: starting.");

        try
        {
            await step.LaunchAsync(context, token).ConfigureAwait(false);
            phase = "waiting for its window";
            await step.WaitReadyAsync(context, token).ConfigureAwait(false);
            phase = "starting the test";
            await step.StartAsync(context, token).ConfigureAwait(false);
            phase = "running the test";
            await step.WaitDoneAsync(context, token).ConfigureAwait(false);
            phase = "capturing the screenshot";
            var saved = await step.CaptureAsync(context, token).ConfigureAwait(false);

            context.Success($"Captured to staging: {saved}");
            if (context.FailedCheck is { } check)
            {
                // The screenshot proves the failure, so it is kept; the step still counts as failed for the card.
                _results[config.Id] = StepResult.Failed;
                SetState(config.Id, StepState.FailedCheck);
                Log(ConsoleLevel.Warning, config.Id, $"Counted as failed for the card: {check}");
            }
            else
            {
                _results[config.Id] = StepResult.Passed;
                SetState(config.Id, StepState.Passed);
            }

            return null;
        }
        catch (OperationCanceledException) when (_abort.IsCancellationRequested || token.IsCancellationRequested)
        {
            _results[config.Id] = StepResult.Failed;
            SetState(config.Id, StepState.Failed);
            var reason = _abortReason ?? "Cancelled.";
            if (_cancelled)
            {
                Log(ConsoleLevel.Error, config.Id, $"Cancelled while {phase}: {reason}");
                return new JobResult(JobOutcome.Cancelled, $"Job cancelled: {reason}", []);
            }

            Log(ConsoleLevel.Error, config.Id, $"Aborted while {phase}: {reason}");
            return new JobResult(JobOutcome.Aborted, $"Job aborted: {reason}", []);
        }
        catch (Exception ex)
        {
            _results[config.Id] = StepResult.Failed;
            return Fail(config, phase, ex);
        }
        finally
        {
            await CloseAsync(step, context).ConfigureAwait(false);
        }
    }

    private async Task CloseAsync(IBenchmarkStep step, StepContext context)
    {
        // Close must run even after cancel, so it gets its own token.
        using var closeCts = new CancellationTokenSource(CloseTimeout);
        try
        {
            await step.CloseAsync(context, closeCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            context.Warn($"Close failed: {ex.Message}");
        }
        finally
        {
            context.KillTrackedProcesses();
        }
    }

    private JobResult Fail(StepConfig config, string phase, Exception ex)
    {
        SetState(config.Id, StepState.Failed);
        var kind = ex is StepCrashedException ? "Crash" : "Error";
        Log(ConsoleLevel.Error, config.Id, $"{kind} while {phase}: {ex.Message}");
        return new JobResult(JobOutcome.Failed, $"{config.DisplayName} failed while {phase}.", []);
    }

    private JobResult MoveToFinal(IReadOnlyList<(IBenchmarkStep Step, StepContext Context)> contexts)
    {
        var saved = new List<string>();
        foreach (var (step, context) in contexts)
        {
            if (context.Config.Optional && _results[context.Config.Id] != StepResult.Passed && !File.Exists(context.OutputPath))
                continue; // the optional step failed before saving anything

            try
            {
                MoveFile(context.OutputPath, context.FinalPath);
                saved.Add(context.FinalPath);
                Log(ConsoleLevel.Success, context.Config.Id, $"Saved {context.FinalPath}");
                (step as ISavedStep)?.OnSaved(context);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log(ConsoleLevel.Error, context.Config.Id, $"Could not move the PNG to {context.FinalPath}: {ex.Message}");
                return new JobResult(JobOutcome.Failed, "Moving the screenshots to the synced folder failed.", saved);
            }
        }

        Log(ConsoleLevel.Success, "job", $"Job passed: {saved.Count} screenshot(s) saved to the synced folder.");
        return new JobResult(JobOutcome.Passed, "Job passed.", saved);
    }

    /// <summary>
    /// Moves <paramref name="source"/> over <paramref name="target"/>. The old target is deleted first because
    /// Windows keeps an existing file's name case, which would leave an old <c>.PNG</c> uppercase.
    /// </summary>
    internal static void MoveFile(string source, string target)
    {
        if (!File.Exists(source))
            throw new IOException($"The staged file '{source}' is missing.");

        var folder = Path.GetDirectoryName(Path.GetFullPath(target));
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        if (File.Exists(target))
            File.Delete(target);

        File.Move(source, target);
    }

    private void ClearStaging()
    {
        try
        {
            if (Directory.Exists(_stagingRoot))
                Directory.Delete(_stagingRoot, recursive: true);
            Directory.CreateDirectory(_stagingRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log(ConsoleLevel.Warning, "job", $"Could not clear the staging folder {_stagingRoot}: {ex.Message}");
        }
    }

    private static string Describe(CardInfo card) =>
        string.Join(' ', new[] { card.Brand, card.Model, card.Variant, card.Suffix }.Where(s => !string.IsNullOrWhiteSpace(s)));

    private void SetState(string stepId, StepState state) => _events?.Report(new StepStateEvent(stepId, state));

    private void Log(ConsoleLevel level, string source, string message) =>
        _events?.Report(new ConsoleEvent(DateTime.Now, level, source, message));
}
