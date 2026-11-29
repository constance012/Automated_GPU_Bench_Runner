using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using GpuBenchRunner.Core.Afterburner;
using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Steam;

namespace GpuBenchRunner.Core.Steps;

/// <summary>What the form picked for the Game step, and where the runner keeps its files.</summary>
/// <param name="Game">The game from the step row's drop-down.</param>
/// <param name="Preset">The saved graphics preset, written into the game's registry key before launch.</param>
/// <param name="Resolution">The fullscreen resolution, e.g. <c>1920x1080</c>.</param>
/// <param name="DataDir">The runner's data folder (the <c>loginusers.vdf.bak</c> copy goes there).</param>
/// <param name="AfterburnerConfigPath">MSI Afterburner's <c>MSIAfterburner.cfg</c>, for its screenshot folder.</param>
public sealed record GameStepSettings(SteamGame Game, GamePreset Preset, string Resolution, string DataDir, string? AfterburnerConfigPath);

/// <summary>
/// The Steam game benchmark (v1.3.0): puts Steam in offline mode, writes the chosen preset and resolution into the game's
/// registry key, starts the game's exe straight into the game (<c>-nolauncher</c>, with its Steam app ID set so it
/// doesn't hand itself over to Steam), chimes when its window is up, and waits up to <c>durationSeconds</c> (15 min)
/// for the operator to run the benchmark, take an Afterburner screenshot and quit. The last Afterburner screenshot of
/// the game becomes the step's PNG and leaves Afterburner's folder once saved. The runner is elevated, so the game is
/// too, as Steam (set to run as administrator on the bench) needs.
/// </summary>
public sealed class GameStep(GameStepSettings settings, ISteamProcess? steam = null, IGraphicsRegistry? registry = null) : ISavedStep, IBenchmarkStep
{
    /// <summary>Longest wait for the operator when <c>durationSeconds</c> is 0.</summary>
    public static readonly TimeSpan DefaultMaxRunTime = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(30);

    /// <summary>Screenshots a little older than the game's start still count (clock and file time rounding).</summary>
    private static readonly TimeSpan CaptureSlack = TimeSpan.FromSeconds(2);

    private readonly ISteamProcess _steam = steam ?? new SteamProcess();
    private readonly IGraphicsRegistry _registry = registry ?? new GraphicsRegistry();
    private DateTime _startedUtc;
    private bool _timedOut;
    private string? _source;

    public string Id => "game";

    public string DisplayName => "Game benchmark";

    private SteamGame Game => settings.Game;

    public async Task LaunchAsync(StepContext context, CancellationToken cancellationToken)
    {
        var steamExe = context.Config.ExePath;
        if (!File.Exists(steamExe))
            throw new FileNotFoundException($"Steam not found at '{steamExe}'.", steamExe);
        var steamDir = Path.GetDirectoryName(steamExe) ?? string.Empty;
        var gameExe = SteamLibrary.FindGameExe(steamDir, Game)
                      ?? throw new FileNotFoundException($"{Game.DisplayName} is not installed in any Steam library.");

        if (ReadCaptureSettings() is null)
            context.Warn("MSI Afterburner's screenshot folder is not set (Settings → Screen capture): the screenshot will not be found.");

        var client = new SteamClient(steamExe, settings.DataDir, _steam);
        var offline = await client.EnsureOfflineAsync(context.Info, cancellationToken).ConfigureAwait(false);
        context.Info(offline == SteamOfflineOutcome.AlreadyOffline ? "Steam is in offline mode." : "Steam restarted in offline mode.");

        _registry.Write(Game.GraphicsKey, settings.Preset.Values.Concat(GameResolutions.Values(settings.Resolution)));
        context.Info($"Graphics: preset {settings.Preset.Name} ({settings.Preset.Values.Count} settings), {settings.Resolution}.");

        var args = Game == SteamGames.ShadowOfTheTombRaider ? "-nolauncher -nodriverwarning" : "-nolauncher";
        var startInfo = new ProcessStartInfo(gameExe, args)
        {
            WorkingDirectory = Path.GetDirectoryName(gameExe) ?? string.Empty,
            UseShellExecute = false,
        };
        var appId = Game.AppId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        startInfo.Environment["SteamAppId"] = appId;
        startInfo.Environment["SteamGameId"] = appId;

        _startedUtc = DateTime.UtcNow;
        var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Could not start {gameExe}.");
        context.TrackProcess(process, isMain: true);
        context.Info($"Started {Game.ExeName} {args} (PID {process.Id}).");
    }

    /// <summary>
    /// Waits for the game's window. A message box instead (the game's "cannot be started while Steam is not running")
    /// fails the step with its text.
    /// </summary>
    public async Task WaitReadyAsync(StepContext context, CancellationToken cancellationToken)
    {
        var process = context.MainProcess ?? throw new InvalidOperationException("The game was not started.");
        var timeout = TimeSpan.FromSeconds(Math.Max(30, context.Config.WindowTimeoutSeconds));
        var deadline = DateTime.UtcNow + timeout;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
                throw new StepCrashedException($"{Game.DisplayName} exited before its window appeared (exit code {process.ExitCode}).");

            foreach (var window in VisibleWindows(process.Id))
            {
                if (window.IsDialog)
                {
                    throw new InvalidOperationException(
                        $"{Game.DisplayName} stopped at a message: \"{window.Text}\"");
                }

                if (window.IsGameWindow)
                {
                    context.Info($"Window found: \"{window.Title}\".");
                    context.Report(new GameReadyEvent(context.Config.Id, Game.DisplayName));
                    return;
                }
            }

            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException($"{Game.DisplayName}'s window did not appear within {timeout.TotalSeconds:0} s.");
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
        }
    }

    public Task StartAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.Info("Your turn: start the game's benchmark, take the Afterburner screenshot of its results, then quit the game.");
        return Task.CompletedTask;
    }

    /// <summary>Waits for the game to close; at the time limit the runner closes it and goes on to the screenshot.</summary>
    public async Task WaitDoneAsync(StepContext context, CancellationToken cancellationToken)
    {
        var process = context.MainProcess ?? throw new InvalidOperationException("The game was not started.");
        var limit = context.Config.DurationSeconds > 0 ? TimeSpan.FromSeconds(context.Config.DurationSeconds) : DefaultMaxRunTime;
        var deadline = _startedUtc + limit;

        while (!process.HasExited)
        {
            try
            {
                // The game closing is the normal end here; only Windows' error report for it is a crash.
                context.ThrowIfCrashed();
            }
            catch (StepCrashedException) when (process.HasExited)
            {
                break;
            }

            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                _timedOut = true;
                context.Warn($"{limit.TotalMinutes:0} minutes are up: closing {Game.DisplayName}.");
                await StepProcess.CloseGracefullyAsync(context, CloseWait, cancellationToken).ConfigureAwait(false);
                context.KillTrackedProcesses();
                break;
            }

            context.ReportCountdown(remaining, limit);
            await Task.Delay(Poll, cancellationToken).ConfigureAwait(false);
        }

        context.ReportCountdown(TimeSpan.Zero, limit);
        if (!_timedOut)
            context.Info($"{Game.DisplayName} closed.");
    }

    /// <summary>Copies the last Afterburner screenshot of the game (converted to PNG when needed) to the staging path.</summary>
    public Task<string> CaptureAsync(StepContext context, CancellationToken cancellationToken)
    {
        var capture = ReadCaptureSettings()
                      ?? throw new InvalidOperationException("MSI Afterburner's screenshot folder is not set, so the game's screenshot can't be found.");
        _source = AfterburnerScreenshots.FindLatest(capture.Folder, Game.ProcessName, _startedUtc - CaptureSlack)
                  ?? throw new FileNotFoundException(
                      $"No Afterburner screenshot of {Game.DisplayName} ({Game.ProcessName}_…) was saved in {capture.Folder} during the run: " +
                      "take one with Afterburner's screen capture hotkey before quitting the game.");

        WindowCapture.PrepareTarget(context.OutputPath);
        if (Path.GetExtension(_source).Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(_source, context.OutputPath);
        }
        else
        {
            using var image = Image.FromFile(_source);
            image.Save(context.OutputPath, ImageFormat.Png);
        }

        context.Info($"Screenshot: {Path.GetFileName(_source)}.");
        if (_timedOut)
            context.Warn("The game was closed at the time limit; the screenshot taken before that is kept.");
        return Task.FromResult(context.OutputPath);
    }

    public async Task CloseAsync(StepContext context, CancellationToken cancellationToken)
    {
        await StepProcess.CloseGracefullyAsync(context, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        context.KillTrackedProcesses();
    }

    /// <summary>The screenshot is in the synced folder now, so Afterburner's copy goes (the others stay).</summary>
    public void OnSaved(StepContext context)
    {
        if (_source is null)
            return;
        try
        {
            File.Delete(_source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            context.Warn($"Could not remove {_source} from Afterburner's folder: {ex.Message}");
        }
    }

    private ScreenCaptureSettings? ReadCaptureSettings()
    {
        if (settings.AfterburnerConfigPath is not { } path || !File.Exists(path))
            return null;
        try
        {
            return AfterburnerScreenshots.ReadSettings(File.ReadAllText(path, AfterburnerConfigFile.FileEncoding));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed record GameWindow(string Title, string ClassName, string Text, int Width, int Height)
    {
        /// <summary>A Windows message box (class <c>#32770</c>), e.g. "cannot be started while Steam is not running".</summary>
        public bool IsDialog => ClassName == "#32770";

        public bool IsGameWindow => !IsDialog && Width >= 320 && Height >= 200;
    }

    private static List<GameWindow> VisibleWindows(int processId)
    {
        var windows = new List<GameWindow>();
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid != processId || !NativeMethods.IsWindowVisible(hWnd))
                return true;

            var className = new StringBuilder(256);
            NativeMethods.GetClassName(hWnd, className, className.Capacity);
            NativeMethods.GetWindowRect(hWnd, out var rect);
            var text = className.ToString() == "#32770" ? DialogText(hWnd) : string.Empty;
            windows.Add(new GameWindow(WindowFinder.GetTitle(hWnd), className.ToString(), text, rect.Right - rect.Left, rect.Bottom - rect.Top));
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    /// <summary>A message box's text: its child controls' text other than the buttons.</summary>
    private static string DialogText(IntPtr dialog)
    {
        var parts = new List<string>();
        NativeMethods.EnumChildWindows(dialog, (child, _) =>
        {
            var className = new StringBuilder(64);
            NativeMethods.GetClassName(child, className, className.Capacity);
            var text = WindowFinder.GetTitle(child);
            if (text.Length > 0 && !className.ToString().Equals("Button", StringComparison.OrdinalIgnoreCase))
                parts.Add(text);
            return true;
        }, IntPtr.Zero);
        return string.Join(" ", parts);
    }
}
