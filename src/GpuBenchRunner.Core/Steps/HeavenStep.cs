using System.Drawing;
using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.Heaven;

namespace GpuBenchRunner.Core.Steps;

/// <summary>
/// Unigine Heaven 4.0: launch <c>Heaven.exe</c> with the launcher's arguments plus the form's API, quality and
/// tessellation, wait for the scene to load, press F9 to start the benchmark, wait until the results dialog
/// appears, then save a crop of the dialog extended up to include the MSI Afterburner overlay.
/// </summary>
public sealed class HeavenStep : IBenchmarkStep
{
    /// <summary>Time for the scene to load after the window appears, before F9 is pressed.</summary>
    public static readonly TimeSpan LoadTime = TimeSpan.FromSeconds(15);

    /// <summary>Longest wait for the results dialog when <c>durationSeconds</c> is 0 (the run takes about 4.5 min).</summary>
    public static readonly TimeSpan DefaultMaxRunTime = TimeSpan.FromMinutes(10);

    /// <summary>Option: pixels below the top of the 3D view where the saved crop starts (0 = include everything above the dialog).</summary>
    public const string CropTopKey = "cropTop";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private Rectangle? _dialog;

    public string Id => "heaven";

    public string DisplayName => "Unigine Heaven";

    public Task LaunchAsync(StepContext context, CancellationToken cancellationToken)
    {
        var config = context.Config;
        var api = config.GetOption(HeavenSettings.ApiKey, HeavenSettings.DefaultApi);
        var quality = config.GetOption(HeavenSettings.QualityKey, HeavenSettings.DefaultQuality);
        var tessellation = config.GetOption(HeavenSettings.TessellationKey, HeavenSettings.DefaultTessellation);
        var resolution = config.GetOption(HeavenSettings.ResolutionKey, Config.Resolutions.Default);

        // Heaven is not DPI-aware: on a scaled display (e.g. a TV at 150%) Windows would stretch its 1920x1080 window
        // to 2880x1620 and the results dialog would land off-screen. The compatibility layer makes it use real pixels.
        StepProcess.Start(context, HeavenSettings.BuildArgs(api, quality, tessellation, resolution), StepProcess.HighDpiAwareLayer);
        context.Info($"Settings: {resolution} windowed, {api}, quality {quality}, tessellation {(HeavenSettings.SupportsTessellation(api) ? tessellation : "Disabled (DirectX 9)")}.");
        return Task.CompletedTask;
    }

    public async Task WaitReadyAsync(StepContext context, CancellationToken cancellationToken)
    {
        var config = context.Config;
        var window = await WindowFinder.WaitForWindowAsync(
            config.WindowTitle, config.WindowMatch, TimeSpan.FromSeconds(config.WindowTimeoutSeconds),
            context.MainProcess?.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
        context.MainWindow = window.Handle;
        context.Info($"Window found: \"{window.Title}\". Letting the scene load for {LoadTime.TotalSeconds:0} s.");
        await context.WaitWatchingAsync(LoadTime, cancellationToken).ConfigureAwait(false);
    }

    public Task StartAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.ThrowIfCrashed();
        InputSender.PressKey(context.MainWindow, InputSender.VkF9);
        context.Info("F9 pressed: benchmark started (26 scenes, about 4.5 minutes).");
        return Task.CompletedTask;
    }

    public async Task WaitDoneAsync(StepContext context, CancellationToken cancellationToken)
    {
        var limit = context.Config.DurationSeconds > 0 ? TimeSpan.FromSeconds(context.Config.DurationSeconds) : DefaultMaxRunTime;
        var deadline = DateTime.UtcNow + limit;

        while (true)
        {
            await context.WaitWatchingAsync(PollInterval, cancellationToken).ConfigureAwait(false);

            // The check reads the screen: a window on top (the runner's form after a click, a pop-up) would hide the
            // results dialog until the time limit, so Heaven is brought back to the front first.
            if (!WindowCapture.IsInFront(context.MainWindow))
            {
                context.BringToFront();
                await Task.Delay(WindowCapture.DefaultSettleDelay, cancellationToken).ConfigureAwait(false);
            }

            using (var frame = WindowCapture.CaptureBitmap(context.MainWindow))
            {
                _dialog = HeavenResults.FindDialog(frame);
                if (_dialog is null && DateTime.UtcNow > deadline)
                {
                    var seen = context.SaveDiagnostic(frame, "no-results-dialog.png");
                    throw new TimeoutException($"Heaven's results dialog did not appear within {limit.TotalMinutes:0} minutes. What Heaven showed: {seen}");
                }
            }

            if (_dialog is not null)
            {
                context.Info("Results dialog detected.");
                return;
            }
        }
    }

    public async Task<string> CaptureAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.ThrowIfCrashed();
        context.BringToFront();
        await Task.Delay(WindowCapture.DefaultSettleDelay, cancellationToken).ConfigureAwait(false);

        using var frame = WindowCapture.CaptureBitmap(context.MainWindow, out var screenBounds);
        var dialog = HeavenResults.FindDialog(frame) ?? _dialog
            ?? throw new InvalidOperationException("Heaven's results dialog is no longer on screen.");

        // The crop reaches up to the top of the 3D view (below the title bar), where the Afterburner overlay sits.
        var viewTop = WindowCapture.GetClientOrigin(context.MainWindow).Y - screenBounds.Top
                      + (int.TryParse(context.Config.GetOption(CropTopKey, "0"), out var offset) ? offset : 0);
        var crop = HeavenResults.CropArea(dialog, frame.Size, viewTop);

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
}
