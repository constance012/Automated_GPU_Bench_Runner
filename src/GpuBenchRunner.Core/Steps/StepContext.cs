using System.Collections.Concurrent;
using System.Diagnostics;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Steps;

/// <summary>Everything a step needs for one run.</summary>
public sealed class StepContext
{
    private readonly ConcurrentBag<Process> _processes = [];
    private readonly IProgress<JobEvent>? _events;
    private readonly ICrashProbe _probe;
    private DateTime? _hungSince;
    private bool _frontWarned;

    public StepContext(
        CardInfo card,
        StepConfig config,
        string stagingRoot,
        IProgress<JobEvent>? events = null,
        ICrashProbe? probe = null,
        string? diagnosticsFolder = null)
    {
        Card = card;
        Config = config;
        DiagnosticsFolder = diagnosticsFolder;
        _events = events;
        _probe = probe ?? CrashProbe.Instance;
        FinalPath = config.BuildOutputPath(card);
        OutputPath = Path.Combine(stagingRoot, config.Id, config.BuildRelativeOutputPath(card));
    }

    public CardInfo Card { get; }

    /// <summary>The job's log folder, where a check saves what it saw when it gives up; null saves next to the staged PNG.</summary>
    public string? DiagnosticsFolder { get; }

    public StepConfig Config { get; }

    /// <summary>
    /// Where the step saves its PNG: a staging folder outside the synced folder. The runner moves it to
    /// <see cref="FinalPath"/> only after every step has finished.
    /// </summary>
    public string OutputPath { get; }

    /// <summary>Final location in the synced folder, e.g. <c>D:\GpuBench\FurMark\GTX 750\...png</c>.</summary>
    public string FinalPath { get; }

    /// <summary>The tool's own process; watched for crashes by <see cref="ThrowIfCrashed"/>.</summary>
    public Process? MainProcess { get; private set; }

    /// <summary>The tool's main window once found; watched for hangs.</summary>
    public IntPtr MainWindow { get; set; }

    /// <summary>How long the window may stay unresponsive before it counts as a crash.</summary>
    public TimeSpan HungTimeout => TimeSpan.FromSeconds(Config.WindowTimeoutSeconds);

    public IReadOnlyCollection<Process> Processes => _processes;

    /// <summary>
    /// Why the card failed this step although it ran to the end (OCCT found VRAM errors); null when it passed. The
    /// screenshot is still saved and the job goes on, but the step counts as failed in the inventory sheet.
    /// </summary>
    public string? FailedCheck { get; private set; }

    /// <summary>Marks the step as failed for the card while letting it finish and save its screenshot.</summary>
    public void FailCheck(string reason) => FailedCheck ??= reason;

    public void Info(string message) => Report(ConsoleLevel.Info, message);

    public void Success(string message) => Report(ConsoleLevel.Success, message);

    public void Warn(string message) => Report(ConsoleLevel.Warning, message);

    public void Error(string message) => Report(ConsoleLevel.Error, message);

    /// <summary>
    /// Brings <paramref name="window"/> (the main window by default) to the front, uncovered, before a screenshot or a
    /// pixel check, which read the screen and would otherwise read whatever lies on top. A failure is a console
    /// warning (once until it works again), and the caller goes on.
    /// </summary>
    public bool BringToFront(IntPtr? window = null)
    {
        var handle = window ?? MainWindow;
        if (handle == IntPtr.Zero)
            return false;
        if (Capture.WindowCapture.BringToFront(handle))
        {
            _frontWarned = false;
            return true;
        }

        if (!_frontWarned)
        {
            _frontWarned = true;
            Warn($"Could not bring {Config.DisplayName}'s window to the front: another window may cover it, so the screenshot may miss it.");
        }

        return false;
    }

    /// <summary>
    /// Saves <paramref name="frame"/> (what a check last looked at before giving up) as <c>&lt;step&gt;-&lt;name&gt;</c> in
    /// the job's log folder, and says so in the console. Returns the path, or a note when saving failed; never throws.
    /// </summary>
    public string SaveDiagnostic(System.Drawing.Bitmap frame, string name)
    {
        try
        {
            var folder = DiagnosticsFolder ?? Path.GetDirectoryName(OutputPath) ?? ".";
            var path = Path.Combine(folder, $"{Config.Id}-{name}");
            Capture.WindowCapture.PrepareTarget(path);
            frame.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Warn($"Saved what the check last saw: {path}");
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException or ArgumentException)
        {
            return $"(could not save a screenshot: {ex.Message})";
        }
    }

    /// <summary>Sends any event to the form (the Game step's <see cref="GameReadyEvent"/>).</summary>
    public void Report(JobEvent jobEvent) => _events?.Report(jobEvent);

    public void ReportCountdown(TimeSpan remaining, TimeSpan total) =>
        _events?.Report(new TimerEvent(Config.Id, remaining, total));

    /// <summary>Remember a child process so Cancel / Close can kill it. <paramref name="isMain"/> also watches it for crashes.</summary>
    public Process TrackProcess(Process process, bool isMain = false)
    {
        _processes.Add(process);
        if (!ChildProcessGuard.Track(process))
            Warn($"PID {process.Id} could not be tied to the runner; it will not be killed if the runner itself crashes.");
        if (isMain)
            MainProcess = process;
        return process;
    }

    /// <summary>
    /// Throws <see cref="StepCrashedException"/> when the main process has exited, its window is gone, Windows shows
    /// an error report for it, or the window has been hung for longer than <see cref="HungTimeout"/>.
    /// </summary>
    public void ThrowIfCrashed()
    {
        if (MainProcess is { } process)
        {
            if (_probe.HasExited(process, out var exitCode))
                throw new StepCrashedException($"{Config.DisplayName} exited unexpectedly (exit code {exitCode}).");

            if (_probe.HasErrorReportFor(process.Id))
                throw new StepCrashedException($"Windows reports that {Config.DisplayName} has stopped working.");
        }

        if (MainWindow == IntPtr.Zero)
            return;

        if (_probe.IsWindowGone(MainWindow))
            throw new StepCrashedException($"{Config.DisplayName}'s window closed unexpectedly.");

        if (_probe.IsHung(MainWindow))
        {
            _hungSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _hungSince.Value > HungTimeout)
                throw new StepCrashedException(
                    $"{Config.DisplayName} has not responded for more than {HungTimeout.TotalSeconds:0} s.");
        }
        else
        {
            _hungSince = null;
        }
    }

    /// <summary>
    /// Waits <paramref name="duration"/>, checking for crashes every second and reporting a countdown when
    /// <paramref name="countdown"/> is set.
    /// </summary>
    public async Task WaitWatchingAsync(TimeSpan duration, CancellationToken cancellationToken, bool countdown = false)
    {
        var end = DateTime.UtcNow + duration;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfCrashed();

            var remaining = end - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            if (countdown)
                ReportCountdown(remaining, duration);

            await Task.Delay(remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1), cancellationToken)
                .ConfigureAwait(false);
        }

        if (countdown)
            ReportCountdown(TimeSpan.Zero, duration);
    }

    /// <summary>Kills every tracked process tree that is still running. Never throws.</summary>
    public void KillTrackedProcesses()
    {
        foreach (var process in _processes)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process already gone.
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Warn($"Could not kill PID {process.Id}: {ex.Message}");
            }
        }
    }

    private void Report(ConsoleLevel level, string message) =>
        _events?.Report(new ConsoleEvent(DateTime.Now, level, Config.Id, message));
}
