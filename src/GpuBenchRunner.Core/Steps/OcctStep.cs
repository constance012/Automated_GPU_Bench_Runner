using System.Drawing;
using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.Occt;

namespace GpuBenchRunner.Core.Steps;

/// <summary>
/// OCCT 17.1 VRAM test, driven without a command line (that needs an Enterprise licence):
/// <list type="number">
/// <item>Before launch, write the VRAM test, duration and memory share into OCCT.config.json (OCCT must be closed).</item>
/// <item>Launch OCCT (OCCT.exe starts OCCTGUI.exe), open Stability Test → VRAM, click START.</item>
/// <item>The free version shows a support pop-up whose START unlocks after a countdown: click it once it unlocks.</item>
/// <item>Wait the duration plus a margin, open Monitoring, expand the status panel, confirm the run finished and check
/// the status dots for errors.</item>
/// <item>Scroll the hardware bar fully right, capture from the separator before the GPU section to the right edge.</item>
/// </list>
/// Positions come from <see cref="OcctLayout"/> (1525x900, fixed through the config) scaled to the real window.
/// </summary>
public sealed class OcctStep : IBenchmarkStep
{
    public const string MemoryPercentKey = "memoryPercent";

    private static readonly TimeSpan StartupTime = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan PopupTimeout = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan FinishMargin = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan FinishTimeout = TimeSpan.FromMinutes(2);

    public string Id => "occt";

    public string DisplayName => "OCCT VRAM";

    public Task LaunchAsync(StepContext context, CancellationToken cancellationToken)
    {
        var config = context.Config;
        var configPath = Path.Combine(Path.GetDirectoryName(config.ExePath) ?? string.Empty, OcctConfigFile.FileName);
        var memoryPercent = int.TryParse(config.GetOption(MemoryPercentKey, "100"), out var percent) ? percent : 100;

        CloseRunningOcct(context);
        if (OcctConfigFile.PrepareVramTest(configPath, Duration(context), memoryPercent))
            context.Info($"OCCT set to the VRAM test: {Duration(context).TotalMinutes:0.#} min, {memoryPercent}% of VRAM.");
        else
            context.Warn($"{configPath} was not found or not understood; OCCT starts with its own duration and memory settings.");

        StepProcess.Start(context);
        return Task.CompletedTask;
    }

    public async Task WaitReadyAsync(StepContext context, CancellationToken cancellationToken)
    {
        var config = context.Config;
        // OCCT.exe unpacks itself and starts OCCTGUI.exe, so match the window by title and watch that process.
        var window = await WindowFinder.WaitForWindowAsync(
            config.WindowTitle, config.WindowMatch, TimeSpan.FromSeconds(config.WindowTimeoutSeconds),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        context.MainWindow = window.Handle;
        TrackWindowProcess(context, window);
        context.Info($"Window found: \"{window.Title}\".");
        await context.WaitWatchingAsync(StartupTime, cancellationToken).ConfigureAwait(false);

        Click(context, OcctLayout.StabilityTest);
        await context.WaitWatchingAsync(TimeSpan.FromSeconds(1.5), cancellationToken).ConfigureAwait(false);
        Click(context, OcctLayout.VramTest);
        await context.WaitWatchingAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
    }

    public async Task StartAsync(StepContext context, CancellationToken cancellationToken)
    {
        Click(context, OcctLayout.Start);
        context.Info("START clicked.");

        // Free version: "Enjoying OCCT?" pop-up; its START unlocks after a countdown of about 10 s.
        var deadline = DateTime.UtcNow + PopupTimeout;
        var sawPopup = false;
        var quietChecks = 0;
        while (DateTime.UtcNow < deadline)
        {
            await context.WaitWatchingAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            OcctPopup state;
            using (var frame = Capture(context))
                state = OcctLayout.ReadPopup(frame);

            switch (state)
            {
                case OcctPopup.Countdown:
                    if (!sawPopup)
                        context.Info("Support pop-up shown; waiting for its START to unlock.");
                    sawPopup = true;
                    break;
                case OcctPopup.StartEnabled:
                    sawPopup = true;
                    Click(context, OcctLayout.PopupStart);
                    context.Info("Pop-up START clicked.");
                    break;
                default:
                    // No pop-up for a few seconds after START (licensed copies show none), or it just closed.
                    if (sawPopup || ++quietChecks >= 5)
                    {
                        context.Info("VRAM test running.");
                        return;
                    }

                    break;
            }
        }

        throw new TimeoutException("OCCT's support pop-up did not close after clicking its START.");
    }

    public async Task WaitDoneAsync(StepContext context, CancellationToken cancellationToken)
    {
        await context.WaitWatchingAsync(Duration(context) + FinishMargin, cancellationToken, countdown: true).ConfigureAwait(false);
        await ShowMonitoringAsync(context, cancellationToken).ConfigureAwait(false);

        var deadline = DateTime.UtcNow + FinishTimeout;
        while (true)
        {
            using (var frame = Capture(context))
            {
                if (OcctLayout.IsFinished(frame))
                {
                    if (OcctLayout.HasErrors(frame))
                        context.Warn("OCCT reports VRAM errors (red status). The screenshot is still saved.");
                    else
                        context.Success("OCCT finished: no errors detected.");
                    return;
                }
            }

            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("OCCT did not show the test as finished.");
            await context.WaitWatchingAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<string> CaptureAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.ThrowIfCrashed();

        // The hardware bar scrolls sideways when its sensors do not fit: scroll it fully right first.
        if (!await Task.Run(() => ScrollHardwareBarRight(context.MainWindow), cancellationToken).ConfigureAwait(false))
            context.Warn("OCCT's hardware bar did not scroll fully right; the GPU section may be cut off.");

        using var frame = Capture(context);
        var crop = OcctLayout.CropArea(frame);
        WindowCapture.PrepareTarget(context.OutputPath);
        using var cropped = frame.Clone(crop, frame.PixelFormat);
        cropped.Save(context.OutputPath, System.Drawing.Imaging.ImageFormat.Png);
        return context.OutputPath;
    }

    public Task CloseAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.KillTrackedProcesses();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Scrolls the hardware bar to its right end with tilt-wheel scrolls (up to three tries, checking the scroll
    /// thumb each time), then parks the mouse on the title bar so no sensor tooltip covers the panel. Returns true when
    /// the bar shows its right end (or fits and has no scroll bar).
    /// </summary>
    internal static bool ScrollHardwareBarRight(IntPtr window)
    {
        var size = WindowCapture.GetVisibleBounds(window).Size;
        var bar = OcctLayout.Scale(OcctLayout.HardwareBar, size);
        var park = OcctLayout.Scale(OcctLayout.ParkMouse, size);
        var scrolledRight = false;

        for (var attempt = 0; attempt < 3 && !scrolledRight; attempt++)
        {
            InputSender.Scroll(window, bar.X, bar.Y, notches: 30, horizontal: true);
            InputSender.MoveTo(window, park.X, park.Y);
            Thread.Sleep(1500); // let the scroll settle and any tooltip fade

            WindowCapture.BringToFront(window);
            Thread.Sleep(300);
            using var frame = WindowCapture.CaptureBitmap(window);
            scrolledRight = OcctLayout.IsBarScrolledRight(frame);
        }

        return scrolledRight;
    }

    /// <summary>Switches to the Monitoring page and expands its status panel (it can open collapsed).</summary>
    private static async Task ShowMonitoringAsync(StepContext context, CancellationToken cancellationToken)
    {
        Click(context, OcctLayout.Monitoring);
        await context.WaitWatchingAsync(TimeSpan.FromSeconds(1.5), cancellationToken).ConfigureAwait(false);

        bool collapsed;
        using (var frame = Capture(context))
            collapsed = OcctLayout.IsPanelCollapsed(frame);
        if (collapsed)
        {
            Click(context, OcctLayout.ExpandPanel);
            await context.WaitWatchingAsync(TimeSpan.FromSeconds(1.5), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>OCCT rewrites its config on exit, so an OCCT left open would undo the settings: close it first.</summary>
    private static void CloseRunningOcct(StepContext context)
    {
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("OCCTGUI"))
        {
            using (process)
            {
                context.Info($"Closing the OCCT that is already open (PID {process.Id}).");
                try
                {
                    process.CloseMainWindow();
                    if (!process.WaitForExit(10_000))
                        process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Already gone.
                }
            }
        }
    }

    /// <summary>Brings OCCT to the front and captures it, so pixel checks never read another window on top.</summary>
    private static Bitmap Capture(StepContext context)
    {
        context.ThrowIfCrashed();
        WindowCapture.BringToFront(context.MainWindow);
        Thread.Sleep(300);
        return WindowCapture.CaptureBitmap(context.MainWindow);
    }

    private static TimeSpan Duration(StepContext context) =>
        TimeSpan.FromSeconds(context.Config.DurationSeconds > 0 ? context.Config.DurationSeconds : 600);

    private static void Click(StepContext context, Point layoutPoint)
    {
        context.ThrowIfCrashed();
        var point = Scale(context, layoutPoint);
        InputSender.Click(context.MainWindow, point.X, point.Y);
    }

    private static Point Scale(StepContext context, Point layoutPoint) =>
        OcctLayout.Scale(layoutPoint, WindowCapture.GetVisibleBounds(context.MainWindow).Size);

    /// <summary>Watches the GUI process: OCCT.exe is only the launcher that starts it and then exits.</summary>
    private static void TrackWindowProcess(StepContext context, WindowInfo window)
    {
        if (context.MainProcess?.Id == window.ProcessId)
            return;
        try
        {
            context.TrackProcess(System.Diagnostics.Process.GetProcessById(window.ProcessId), isMain: true);
        }
        catch (ArgumentException)
        {
            // Already gone; the crash check reports it.
        }
    }
}
