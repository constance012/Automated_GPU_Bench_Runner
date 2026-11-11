using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Config;

/// <summary>Root of config.example.json / config.local.json.</summary>
public sealed class AppConfig
{
    /// <summary>Steps in run order.</summary>
    public List<StepConfig> Steps { get; set; } = [];

    public WatchdogConfig Watchdog { get; set; } = new();

    public UploadConfig Upload { get; set; } = new();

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
            if (string.IsNullOrWhiteSpace(step.ExePath))
                errors.Add($"{label}: exePath is empty.");
            if (string.IsNullOrWhiteSpace(step.WindowTitle))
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

        return errors;
    }
}

public sealed class WatchdogConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>Abort the running step above this GPU temperature.</summary>
    public int MaxTemperatureC { get; set; } = 90;

    public int PollSeconds { get; set; } = 2;
}

public sealed class UploadConfig
{
    /// <summary>Which <c>IUploader</c> to use. Only "TeraBoxPlaywright" is planned for now.</summary>
    public string Provider { get; set; } = "TeraBoxPlaywright";

    /// <summary>Persistent browser profile holding the TeraBox login. Never commit this folder.</summary>
    public string ProfileDir { get; set; } = ".playwright-profile";

    public string BaseUrl { get; set; } = "https://www.terabox.com";
}
