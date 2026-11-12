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

    private Task<JobResult> Run(params FakeStep[] steps) => CreateRunner(steps).RunAsync();

    private JobRunner CreateRunner(params FakeStep[] steps) =>
        new(steps.Select(s => new PlannedStep(s, Config(s.Id))).ToList(), Card, Staging,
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

    private sealed class FakeStep(string id) : IBenchmarkStep
    {
        public string Id => id;

        public string DisplayName => id;

        public string? ThrowIn { get; init; }

        public Exception Exception { get; init; } = new InvalidOperationException("boom");

        public bool BlockInWaitDone { get; init; }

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
