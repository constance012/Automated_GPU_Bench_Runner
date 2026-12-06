using System.Text.RegularExpressions;
using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.FurMark;

namespace GpuBenchRunner.Core.Steps;

/// <summary>
/// FurMark 2: launch <c>furmark.exe --demo furmark-gl ...</c>, wait for the render window, start our own timer at
/// the first rendered frame (the title shows an FPS figure), wait <c>durationSeconds</c> while watching for crashes,
/// capture, then kill the process.
/// </summary>
public sealed partial class FurMarkStep : IBenchmarkStep
{
    public string Id => "furmark";

    public string DisplayName => "FurMark 2";

    [GeneratedRegex(@"(\d+)\s*FPS", RegexOptions.IgnoreCase)]
    private static partial Regex FpsRegex();

    /// <summary>
    /// True once the title reports a frame rate above zero. The window first appears with "0 FPS" before anything
    /// is drawn, so that does not count.
    /// </summary>
    internal static bool IsRendering(string title)
    {
        var match = FpsRegex().Match(title);
        return match.Success && int.TryParse(match.Groups[1].Value, out var fps) && fps > 0;
    }

    /// <summary>The form's options as FurMark arguments: <c>--vsync 0</c> or <c>--vsync 1</c>.</summary>
    internal static string OptionArgs(Config.StepConfig config) => $"--vsync {(config.Vsync ? 1 : 0)}";

    public Task LaunchAsync(StepContext context, CancellationToken cancellationToken)
    {
        StepProcess.Start(context, OptionArgs(context.Config));
        context.Info(context.Config.Vsync
            ? "VSync on: the frame rate is capped at the monitor's refresh rate."
            : "VSync off: the frame rate is not capped (unless the driver or a frame limiter forces it).");
        return Task.CompletedTask;
    }

    public async Task WaitReadyAsync(StepContext context, CancellationToken cancellationToken)
    {
        var config = context.Config;
        var timeout = TimeSpan.FromSeconds(config.WindowTimeoutSeconds);

        var window = await WindowFinder.WaitForWindowAsync(
            config.WindowTitle, config.WindowMatch, timeout, context.MainProcess?.Id,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        context.MainWindow = window.Handle;
        context.Info($"Window found: \"{window.Title}\".");

        // First rendered frame: FurMark puts the frame rate in its title once it is drawing.
        var deadline = DateTime.UtcNow + timeout;
        while (!IsRendering(WindowFinder.GetTitle(window.Handle)))
        {
            context.ThrowIfCrashed();
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"FurMark's window did not start rendering within {timeout.TotalSeconds:0} s.");
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task StartAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.Info($"First frame rendered; {FormatDuration(Duration(context))} timer started.");
        return Task.CompletedTask;
    }

    public async Task WaitDoneAsync(StepContext context, CancellationToken cancellationToken)
    {
        await context.WaitWatchingAsync(Duration(context), cancellationToken, countdown: true).ConfigureAwait(false);
        context.Info("Timer finished.");
    }

    /// <summary>
    /// Saves FurMark's "Demo monitor" side panel (elapsed time, FPS, each GPU's temperature, usage and VRAM), found by
    /// <see cref="FurMarkPanel"/>; the whole window when the panel cannot be found.
    /// </summary>
    public async Task<string> CaptureAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.ThrowIfCrashed();
        var window = context.MainWindow;
        DpiAwareness.EnsurePerMonitorV2();
        context.BringToFront(window);
        await Task.Delay(WindowCapture.DefaultSettleDelay, cancellationToken).ConfigureAwait(false);

        using var frame = WindowCapture.CaptureBitmap(window, out var screen);
        var clientTop = WindowCapture.GetClientOrigin(window).Y - screen.Y;
        var panel = FurMarkPanel.Find(frame, clientTop, WindowCapture.GetScale(window));

        WindowCapture.PrepareTarget(context.OutputPath);
        if (panel is { } area)
        {
            using var cropped = frame.Clone(area, frame.PixelFormat);
            cropped.Save(context.OutputPath, System.Drawing.Imaging.ImageFormat.Png);
            context.Info($"Saved FurMark's side panel ({area.Width}x{area.Height} px).");
        }
        else
        {
            frame.Save(context.OutputPath, System.Drawing.Imaging.ImageFormat.Png);
            context.Warn("FurMark's side panel was not found; the whole window is saved instead.");
            context.SaveDiagnostic(frame, "panel-not-found.png");
        }

        return context.OutputPath;
    }

    /// <summary>The spec kills FurMark after the capture; the runner's KillTrackedProcesses does it right after.</summary>
    public Task CloseAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.KillTrackedProcesses();
        return Task.CompletedTask;
    }

    private static TimeSpan Duration(StepContext context) =>
        TimeSpan.FromSeconds(context.Config.DurationSeconds > 0 ? context.Config.DurationSeconds : 600);

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalMinutes >= 1 && duration.Seconds == 0 ? $"{duration.TotalMinutes:0}-minute" : $"{duration.TotalSeconds:0}-second";
}
