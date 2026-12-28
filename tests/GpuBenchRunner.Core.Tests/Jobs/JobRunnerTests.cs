using System.Diagnostics;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Naming;
using GpuBenchRunner.Core.Steps;

namespace GpuBenchRunner.Core.Tests.Jobs;

public sealed class JobRunnerTests : IDisposable
{
    private static readonly CardInfo Card = new("Galax", "GTX 750", "Slim", "OC");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));
    private readonly List<JobEvent> _events = [];

    private string Synced => Path.Combine(_root, "synced");

    private string Staging => Path.Combine(_root, "staging");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Passing_job_moves_every_png_to_the_synced_folder()
    {
        var a = new FakeStep("a");
        var b = new FakeStep("b");

        var result = await Run(a, b);

        Assert.Equal(JobOutcome.Passed, result.Outcome);
        Assert.Equal(
            [Path.Combine(Synced, "a", "GTX 750", "Galax_GTX_750_OC_a.png"), Path.Combine(Synced, "b", "GTX 750", "Galax_GTX_750_OC_b.png")],
            result.SavedFiles);
        Assert.All(result.SavedFiles, f => Assert.True(File.Exists(f)));
        Assert.Empty(Directory.GetFiles(Staging, "*.png", SearchOption.AllDirectories));
        Assert.True(a.Closed && b.Closed);
    }

    [Fact]
    public async Task Crash_aborts_the_job_skips_the_rest_and_moves_nothing()
    {
        var a = new FakeStep("a");
        var b = new FakeStep("b") { ThrowIn = "WaitDone", Exception = new StepCrashedException("FurMark exited unexpectedly (exit code -1).") };
        var c = new FakeStep("c");

        var result = await Run(a, b, c);

        Assert.Equal(JobOutcome.Failed, result.Outcome);
        Assert.Empty(result.SavedFiles);
        Assert.False(Directory.Exists(Synced));
        Assert.True(b.Closed);
        Assert.False(c.Launched);
        Assert.Contains(_events.OfType<StepStateEvent>(), e => e is { StepId: "c", State: StepState.Skipped });
        Assert.Contains(_events.OfType<ConsoleEvent>(),
            e => e.Level == ConsoleLevel.Error && e.Source == "b" && e.Message.Contains("Crash while running the test") && e.Message.Contains("exit code -1"));
    }

    [Fact]
    public async Task Abort_stops_the_job_closes_the_step_and_moves_nothing()
    {
        var a = new FakeStep("a") { BlockInWaitDone = true };
        var runner = CreateRunner(a);

        var run = runner.RunAsync();
        await a.WaitingDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        runner.Abort("GPU at 96 °C is above the 95 °C limit.");
        var result = await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(JobOutcome.Aborted, result.Outcome);
        Assert.Contains("96 °C", result.Message);
        Assert.True(a.Closed);
        Assert.False(Directory.Exists(Synced));
    }

    [Fact]
    public async Task Each_step_reports_passed_failed_or_not_run()
    {
        var a = new FakeStep("a");
        var b = new FakeStep("b") { ThrowIn = "WaitDone", Exception = new StepCrashedException("crashed") };
        var c = new FakeStep("c");

        var result = await Run(a, b, c);

        Assert.Equal(StepResult.Passed, result.Steps["a"]);
        Assert.Equal(StepResult.Failed, result.Steps["b"]);
        Assert.Equal(StepResult.NotRun, result.Steps["c"]);
        Assert.Equal(["a", "b", "c"], result.Steps.Keys);
    }

    [Fact]
    public async Task A_failed_check_keeps_the_screenshot_but_fails_the_step_for_the_card()
    {
        var a = new FakeStep("a") { FailCheck = "OCCT reported VRAM errors." };
        var b = new FakeStep("b");

        var result = await Run(a, b);

        Assert.Equal(JobOutcome.Passed, result.Outcome);
        Assert.Equal(2, result.SavedFiles.Count);
        Assert.Equal(StepResult.Failed, result.Steps["a"]);
        Assert.Equal(StepResult.Passed, result.Steps["b"]);
        Assert.Contains(_events.OfType<StepStateEvent>(), e => e is { StepId: "a", State: StepState.FailedCheck });
    }

    [Fact]
    public async Task A_watchdog_abort_fails_the_running_step()
    {
        var a = new FakeStep("a");
        var b = new FakeStep("b") { BlockInWaitDone = true };
        var c = new FakeStep("c");
        var runner = CreateRunner(a, b, c);

        var run = runner.RunAsync();
        await b.WaitingDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        runner.Abort("GPU at 96 °C is above the 95 °C limit.");
        var result = await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(JobOutcome.Aborted, result.Outcome);
        Assert.Equal(StepResult.Passed, result.Steps["a"]);
        Assert.Equal(StepResult.Failed, result.Steps["b"]);
        Assert.Equal(StepResult.NotRun, result.Steps["c"]);
    }

    [Fact]
    public async Task Cancel_by_the_operator_ends_the_job_as_cancelled()
    {
        var a = new FakeStep("a") { BlockInWaitDone = true };
        var runner = CreateRunner(a);

        var run = runner.RunAsync();
        await a.WaitingDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        runner.Cancel("Cancelled by the operator.");
        runner.Abort("GPU at 96 °C is above the 95 °C limit."); // a later abort doesn't turn it into an abort
        var result = await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(JobOutcome.Cancelled, result.Outcome);
        Assert.Contains("Cancelled by the operator", result.Message);
        Assert.True(a.Closed);
        Assert.False(Directory.Exists(Synced));
    }

    [Fact]
    public async Task Staging_is_cleared_when_a_job_starts()
    {
        Directory.CreateDirectory(Staging);
        var stale = Path.Combine(Staging, "old.png");
        File.WriteAllText(stale, "old");

        await Run(new FakeStep("a"));

        Assert.False(File.Exists(stale));
    }

    [Fact]
    public void MoveFile_replaces_an_uppercase_png_with_a_lowercase_one()
    {
        var folder = Path.Combine(Synced, "x");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "card.PNG"), "old");
        var source = Path.Combine(_root, "card.png");
        File.WriteAllText(source, "new");

        JobRunner.MoveFile(source, Path.Combine(folder, "card.png"));

        var file = Assert.Single(Directory.GetFiles(folder));
        Assert.Equal("card.png", Path.GetFileName(file));
        Assert.Equal("new", File.ReadAllText(file));
    }

    [Fact]
    public void ThrowIfCrashed_reports_an_exited_main_process_with_its_exit_code()
    {
        var context = new StepContext(Card, Config("a"), Staging);
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 3") { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit();
        context.TrackProcess(process, isMain: true);

        var ex = Assert.Throws<StepCrashedException>(context.ThrowIfCrashed);
        Assert.Contains("exit code 3", ex.Message);
    }

    [Fact]
    public async Task A_window_hung_longer_than_the_timeout_counts_as_a_crash()
    {
        var config = Config("a");
        config.WindowTimeoutSeconds = 1;
        var context = new StepContext(Card, config, Staging, probe: new FakeProbe { Hung = true }) { MainWindow = new IntPtr(1) };

        context.ThrowIfCrashed(); // first sighting starts the clock
        await Task.Delay(1200);

        Assert.Throws<StepCrashedException>(context.ThrowIfCrashed);
    }

    [Fact]
    public async Task A_failed_optional_step_fails_alone_and_the_others_are_still_saved()
    {
        var a = new FakeStep("a");
        var game = new FakeStep("game") { Optional = true, ThrowIn = "Capture", Exception = new FileNotFoundException("No Afterburner screenshot.") };

        var result = await Run(a, game);

        Assert.Equal(JobOutcome.Passed, result.Outcome);
        Assert.Equal([Path.Combine(Synced, "a", "GTX 750", "Galax_GTX_750_OC_a.png")], result.SavedFiles);
        Assert.Equal(StepResult.Failed, result.Steps["game"]);
        Assert.Equal(StepResult.Passed, result.Steps["a"]);
        Assert.True(game.Closed);
        Assert.False(game.Saved);
        Assert.Contains(_events.OfType<ConsoleEvent>(), e => e.Source == "game" && e.Message.Contains("the job goes on"));
    }

    [Fact]
    public async Task A_failed_optional_step_before_others_lets_them_run()
    {
        var game = new FakeStep("game") { Optional = true, ThrowIn = "Launch" };
        var b = new FakeStep("b");

        var result = await Run(game, b);

        Assert.Equal(JobOutcome.Passed, result.Outcome);
        Assert.True(b.Launched);
        Assert.Single(result.SavedFiles);
    }

    [Fact]
    public async Task An_abort_during_an_optional_step_still_stops_the_job()
    {
        var a = new FakeStep("a");
        var game = new FakeStep("game") { Optional = true, BlockInWaitDone = true };
        var runner = CreateRunner(a, game);

        var run = runner.RunAsync();
        await game.WaitingDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        runner.Abort("GPU at 96 °C is above the 95 °C limit.");
        var result = await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(JobOutcome.Aborted, result.Outcome);
        Assert.False(Directory.Exists(Synced));
    }

    [Fact]
    public async Task A_saved_step_hears_when_its_png_reached_the_synced_folder()
    {
        var game = new FakeStep("game") { Optional = true };

        var result = await Run(game);

        Assert.Equal(JobOutcome.Passed, result.Outcome);
        Assert.True(game.Saved);
        Assert.True(File.Exists(Assert.Single(result.SavedFiles)));
    }

    [Fact]
    public async Task A_rerun_runs_only_the_failed_and_skipped_steps_and_moves_the_kept_PNGs_too()
    {
        var a = new FakeStep("a");
        var b = new FakeStep("b") { ThrowIn = "WaitDone" };
        var c = new FakeStep("c");
        var first = CreateRunner(a, b, c);
        var failed = await first.RunAsync();

        Assert.True(JobRunner.CanRerun(failed));
        var kept = Assert.Single(first.Passed);
        Assert.Same(a, kept.Planned.Step);

        var b2 = new FakeStep("b");
        var c2 = new FakeStep("c");
        var rerun = new JobRunner([new PlannedStep(b2, Config("b")), new PlannedStep(c2, Config("c"))], Card, Staging,
            new SyncProgress(_events), new FakeProbe(), carried: first.Passed);
        var result = await rerun.RunAsync();

        Assert.Equal(JobOutcome.Passed, result.Outcome);
        Assert.Equal(["a", "b", "c"], result.Steps.Keys);
        Assert.All(result.Steps.Values, r => Assert.Equal(StepResult.Passed, r));
        Assert.Equal(3, result.SavedFiles.Count);
        Assert.Equal("a", File.ReadAllText(Path.Combine(Synced, "a", "GTX 750", "Galax_GTX_750_OC_a.png")));
        Assert.True(a.Saved); // the carried step's own tidy-up runs when its PNG is moved
        Assert.Empty(rerun.Passed);
    }

    [Fact]
    public async Task A_kept_PNG_keeps_its_name_when_the_steps_minutes_change_before_the_rerun()
    {
        var config = Config("a");
        config.DurationSeconds = 600;
        config.FileNameTemplate = "{brand}_{minutes}_Mins";
        var a = new FakeStep("a");
        var first = new JobRunner([new PlannedStep(a, config), new PlannedStep(new FakeStep("b") { ThrowIn = "WaitDone" }, Config("b"))],
            Card, Staging, new SyncProgress(_events), new FakeProbe());
        await first.RunAsync();

        config.DurationSeconds = 300;
        var rerun = new JobRunner([new PlannedStep(new FakeStep("b"), Config("b"))], Card, Staging,
            new SyncProgress(_events), new FakeProbe(), carried: first.Passed);
        var result = await rerun.RunAsync();

        Assert.Equal(JobOutcome.Passed, result.Outcome);
        Assert.Contains(result.SavedFiles, f => Path.GetFileName(f) == "Galax_10_Mins.png");
    }

    [Fact]
    public async Task A_cancelled_or_aborted_job_is_not_offered_a_rerun()
    {
        Assert.False(JobRunner.CanRerun(new JobResult(JobOutcome.Cancelled, "", [])));
        Assert.False(JobRunner.CanRerun(new JobResult(JobOutcome.Aborted, "", [])));
        Assert.False(JobRunner.CanRerun(new JobResult(JobOutcome.Passed, "", [])));

        var a = new FakeStep("a") { BlockInWaitDone = true };
        var runner = CreateRunner(new FakeStep("first"), a);
        var run = runner.RunAsync();
        await a.WaitingDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        runner.Abort("GPU at 96 °C.");
        Assert.False(JobRunner.CanRerun(await run.WaitAsync(TimeSpan.FromSeconds(5))));
    }

    private Task<JobResult> Run(params FakeStep[] steps) => CreateRunner(steps).RunAsync();

    private JobRunner CreateRunner(params FakeStep[] steps) =>
        new(steps.Select(s =>
            {
                var config = Config(s.Id);
                config.Optional = s.Optional;
                return new PlannedStep(s, config);
            }).ToList(), Card, Staging,
            new SyncProgress(_events), new FakeProbe());

    private StepConfig Config(string id) => new()
    {
        Id = id,
        DisplayName = id.ToUpperInvariant(),
        ExePath = "x.exe",
        WindowTitle = "x",
        LocalFolder = Path.Combine(Synced, id),
        SubfolderTemplate = "{model}",
        FileNameTemplate = "{brand}_{model}_{suffix}_" + id,
    };

    /// <summary>Records events synchronously (Progress&lt;T&gt; would post them to the thread pool).</summary>
    private sealed class SyncProgress(List<JobEvent> sink) : IProgress<JobEvent>
    {
        public void Report(JobEvent value)
        {
            lock (sink)
                sink.Add(value);
        }
    }

    private sealed class FakeProbe : ICrashProbe
    {
        public bool Hung { get; init; }

        public bool HasExited(Process process, out int exitCode)
        {
            exitCode = 0;
            return false;
        }

        public bool IsWindowGone(IntPtr hWnd) => false;

        public bool IsHung(IntPtr hWnd) => Hung;

        public bool HasErrorReportFor(int processId) => false;
    }

    private sealed class FakeStep(string id) : IBenchmarkStep, ISavedStep
    {
        public string Id => id;

        public bool Optional { get; init; }

        public bool Saved { get; private set; }

        public void OnSaved(StepContext context) => Saved = File.Exists(context.FinalPath);

        public string DisplayName => id;

        public string? ThrowIn { get; init; }

        public Exception Exception { get; init; } = new InvalidOperationException("boom");

        public bool BlockInWaitDone { get; init; }

        /// <summary>Reported from WaitDone, as OCCT does when it finds VRAM errors.</summary>
        public string? FailCheck { get; init; }

        public TaskCompletionSource WaitingDone { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Launched { get; private set; }

        public bool Closed { get; private set; }

        public Task LaunchAsync(StepContext context, CancellationToken cancellationToken)
        {
            Launched = true;
            return Maybe("Launch");
        }

        public Task WaitReadyAsync(StepContext context, CancellationToken cancellationToken) => Maybe("WaitReady");

        public Task StartAsync(StepContext context, CancellationToken cancellationToken) => Maybe("Start");

        public async Task WaitDoneAsync(StepContext context, CancellationToken cancellationToken)
        {
            await Maybe("WaitDone");
            if (FailCheck is not null)
                context.FailCheck(FailCheck);
            if (BlockInWaitDone)
            {
                WaitingDone.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
        }

        public async Task<string> CaptureAsync(StepContext context, CancellationToken cancellationToken)
        {
            await Maybe("Capture");
            Directory.CreateDirectory(Path.GetDirectoryName(context.OutputPath)!);
            await File.WriteAllTextAsync(context.OutputPath, id, cancellationToken);
            return context.OutputPath;
        }

        public Task CloseAsync(StepContext context, CancellationToken cancellationToken)
        {
            Closed = true;
            return Task.CompletedTask;
        }

        private Task Maybe(string phase) => ThrowIn == phase ? Task.FromException(Exception) : Task.CompletedTask;
    }
}
