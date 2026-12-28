using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Config;

/// <summary>Root of config.example.json / config.local.json.</summary>
public sealed class AppConfig
{
    /// <summary>Steps in run order.</summary>
    public List<StepConfig> Steps { get; set; } = [];

    public WatchdogConfig Watchdog { get; set; } = new();

    public TeraBoxConfig TeraBox { get; set; } = new();

    public AfterburnerConfig Afterburner { get; set; } = new();

    public InventoryConfig Inventory { get; set; } = new();

    public SoundConfig Sounds { get; set; } = new();

    public DriverConfig Driver { get; set; } = new();

    public UpdateConfig Updates { get; set; } = new();

    /// <summary>
    /// Where steps save PNGs until every step has finished. Must be outside the synced folder. Empty means
    /// <c>%LocalAppData%\GpuBenchRunner\staging</c>.
    /// </summary>
    public string StagingFolder { get; set; } = string.Empty;

    public static string DefaultStagingFolder => Path.Combine(AppPaths.UserDataDir, "staging");

    public string ResolveStagingFolder() =>
        string.IsNullOrWhiteSpace(StagingFolder) ? DefaultStagingFolder : Environment.ExpandEnvironmentVariables(StagingFolder);

    public StepConfig? GetStep(string id) =>
        Steps.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns human-readable problems; empty when the config is usable.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (Steps.Count == 0)
            errors.Add("No steps configured.");

        foreach (var dup in Steps.GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"Step id '{dup.Key}' is used more than once.");

        foreach (var step in Steps)
        {
            var label = string.IsNullOrWhiteSpace(step.Id) ? "(step without id)" : step.Id;

            if (string.IsNullOrWhiteSpace(step.Id))
                errors.Add($"{label}: id is empty.");
            // exePath is checked per checked step by JobValidator: unticked steps may leave it empty.
            // The Game step finds the game's window by its process, so it has no title to match.
            if (string.IsNullOrWhiteSpace(step.WindowTitle) && !step.Id.Equals("game", StringComparison.OrdinalIgnoreCase))
                errors.Add($"{label}: windowTitle is empty.");
            if (string.IsNullOrWhiteSpace(step.LocalFolder))
                errors.Add($"{label}: localFolder is empty.");
            if (step.DurationSeconds < 0)
                errors.Add($"{label}: durationSeconds must be 0 or more.");
            if (step.WindowTimeoutSeconds <= 0)
                errors.Add($"{label}: windowTimeoutSeconds must be more than 0.");

            try
            {
                FileNameBuilder.Validate(step.FileNameTemplate);
            }
            catch (FileNameTemplateException ex)
            {
                errors.Add($"{label}: {ex.Message}");
            }

            if (!string.IsNullOrWhiteSpace(step.SubfolderTemplate))
            {
                try
                {
                    FileNameBuilder.Validate(step.SubfolderTemplate);
                }
                catch (FileNameTemplateException ex)
                {
                    errors.Add($"{label}: subfolderTemplate: {ex.Message}");
                }
            }
        }

        if (Watchdog.Enabled && Watchdog.MaxTemperatureC <= 0)
            errors.Add("watchdog.maxTemperatureC must be more than 0.");
        if (Watchdog.Enabled && Watchdog.PollSeconds <= 0)
            errors.Add("watchdog.pollSeconds must be more than 0.");
        if (Watchdog.Enabled && Watchdog.WarnTemperatureC >= Watchdog.MaxTemperatureC)
            errors.Add("watchdog.warnTemperatureC must be below watchdog.maxTemperatureC.");

        errors.AddRange(Inventory.Validate());
        return errors;
    }
}

public sealed class WatchdogConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>Above this GPU temperature the form shows a high-temperature warning; the job continues.</summary>
    public int WarnTemperatureC { get; set; } = 85;

    /// <summary>Above this GPU temperature the job is aborted and its processes killed.</summary>
    public int MaxTemperatureC { get; set; } = 95;

    public int PollSeconds { get; set; } = 2;
}

/// <summary>
/// MSI Afterburner's on-screen display, captured in Heaven's screenshot: after every GPU-Z detection its GPU graphs
/// get each GPU's model and memory type as group names and move to the top (<c>Core.Afterburner</c>).
/// </summary>
public sealed class AfterburnerConfig
{
    /// <summary>Label Afterburner's GPU graphs with the GPUs GPU-Z found; the form's checkbox.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>MSIAfterburner.exe; empty = the running Afterburner's, else the default install folder's.</summary>
    public string ExePath { get; set; } = string.Empty;
}

/// <summary>
/// The Driver tab (v1.4.0, <c>Core.Drivers</c>): DDU's exe, the driver package cache and whether DDU runs in Safe Mode,
/// all set on the tab.
/// </summary>
public sealed class DriverConfig
{
    /// <summary>"Display Driver Uninstaller.exe".</summary>
    public string DduPath { get; set; } = string.Empty;

    /// <summary>Where driver packages are kept; empty = <c>%LocalAppData%\GpuBenchRunner\drivers</c>.</summary>
    public string CacheFolder { get; set; } = string.Empty;

    /// <summary>Run DDU in Safe Mode: one more restart (into Safe Mode, then back to normal Windows).</summary>
    public bool InstallInSafeMode { get; set; }

    public static string DefaultCacheFolder => Path.Combine(AppPaths.UserDataDir, "drivers");

    public string ResolveCacheFolder() =>
        string.IsNullOrWhiteSpace(CacheFolder) ? DefaultCacheFolder : Environment.ExpandEnvironmentVariables(CacheFolder);
}

/// <summary>The runner's own updates from GitHub (<c>Core.Updates</c>), checked only from the Runner updates row's button.</summary>
public sealed class UpdateConfig
{
    /// <summary>Also offer pre-releases (<c>vX.Y.Z-test</c>); the row's checkbox.</summary>
    public bool IncludeTestBuilds { get; set; }
}

/// <summary>
/// The alert sounds (<c>Core.Sounds</c>): mute, volume and output device are set on the form's Sound row; the repeat
/// timings only here.
/// </summary>
public sealed class SoundConfig
{
    public bool Muted { get; set; }

    /// <summary>0–100, on top of Windows' own volume.</summary>
    public int Volume { get; set; } = 100;

    /// <summary>
    /// The playback device's name without the driver part in brackets ("SAMSUNG" for "SAMSUNG (NVIDIA High Definition
    /// Audio)"), so the same TV is found behind every card's HDMI audio. Empty = Windows' default device.
    /// </summary>
    public string OutputDevice { get; set; } = string.Empty;

    /// <summary>How often the end-of-job sounds (passed, failed) repeat until the form is clicked.</summary>
    public int JobEndRepeatSeconds { get; set; } = 30;

    /// <summary>How often the watchdog abort siren repeats until the form is clicked.</summary>
    public int AbortRepeatSeconds { get; set; } = 10;

    /// <summary>Repeating sounds stop by themselves after this long.</summary>
    public int RepeatMinutes { get; set; } = 5;
}

/// <summary>
/// The TeraBox desktop client's folder backup uploads the PNGs, so the app only starts the client
/// (it does not start with Windows on the bench PC).
/// </summary>
public sealed class TeraBoxConfig
{
    /// <summary>Path to the TeraBox desktop client; started on app launch if it is not running. Empty = don't start it.</summary>
    public string ClientExePath { get; set; } = string.Empty;
}
