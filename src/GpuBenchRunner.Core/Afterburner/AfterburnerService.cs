namespace GpuBenchRunner.Core.Afterburner;

public enum AfterburnerOutcome
{
    /// <summary>The file was changed and Afterburner restarted.</summary>
    Labelled,

    /// <summary>The graphs already had these group names and this order; nothing was written.</summary>
    UpToDate,

    /// <summary>No Afterburner at the set path, running, or in the default folder.</summary>
    NotFound,

    /// <summary>Afterburner lists none of the graphs of the GPUs GPU-Z found, under any GPU count's names; nothing was changed.</summary>
    Mismatch,

    /// <summary>Afterburner didn't exit when asked; nothing was changed.</summary>
    NotClosed,

    /// <summary>The file couldn't be read or written.</summary>
    Failed,
}

public sealed record AfterburnerResult(
    AfterburnerOutcome Outcome,
    string Message,
    string? ExePath = null,
    IReadOnlyList<string>? Skipped = null,
    IReadOnlyList<string>? Ticked = null,
    IReadOnlyList<string>? Added = null)
{
    public bool IsProblem => Outcome is AfterburnerOutcome.NotFound or AfterburnerOutcome.Mismatch
        or AfterburnerOutcome.NotClosed or AfterburnerOutcome.Failed;
}

/// <summary>
/// Labels MSI Afterburner's GPU graphs with the GPUs GPU-Z found (<see cref="AfterburnerLabels"/>). Afterburner only
/// reads <c>MSIAfterburner.cfg</c> when it starts (checked on the bench: a file edited while it runs reaches its
/// properties dialog but not the OSD), so when something would change it is closed, the file is edited and it is
/// started again. The file is read again after Afterburner exits, since it may save its settings then. A copy of the
/// file as it was goes to <c>MSIAfterburner.cfg.bak</c> in <paramref name="backupDir"/>.
/// </summary>
public sealed class AfterburnerService(
    string configuredExePath,
    string backupDir,
    IAfterburnerProcess? process = null,
    Func<string>? defaultExePath = null,
    TimeSpan? closeTimeout = null)
{
    public const string BackupFileName = AfterburnerConfigFile.FileName + ".bak";

    private readonly IAfterburnerProcess _process = process ?? new AfterburnerProcess();
    private readonly Func<string> _defaultExePath = defaultExePath ?? (() => AfterburnerProcess.DefaultExePath);
    private readonly TimeSpan _closeTimeout = closeTimeout ?? TimeSpan.FromSeconds(15);

    /// <summary>The set path when it exists, else the running Afterburner's, else the default install's; null if none.</summary>
    public string? FindExePath()
    {
        if (configuredExePath.Trim() is { Length: > 0 } configured && File.Exists(configured))
            return configured;
        if (_process.RunningExePath() is { } running)
            return running;
        var fallback = _defaultExePath();
        return File.Exists(fallback) ? fallback : null;
    }

    public static string ConfigPathFor(string exePath) =>
        Path.Combine(Path.GetDirectoryName(exePath) ?? string.Empty, "Profiles", AfterburnerConfigFile.FileName);

    public async Task<AfterburnerResult> LabelAsync(
        IReadOnlyList<AfterburnerGpu> gpus,
        Action<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (gpus.Count == 0)
            return new AfterburnerResult(AfterburnerOutcome.Failed, "No GPU from GPU-Z to label Afterburner's graphs with.");

        var exePath = FindExePath();
        if (exePath is null)
            return new AfterburnerResult(AfterburnerOutcome.NotFound,
                "MSI Afterburner was not found: set its path on the MSI Afterburner row.");

        var configPath = ConfigPathFor(exePath);
        var labels = AfterburnerLabels.For(gpus);
        AfterburnerPlan plan;
        try
        {
            plan = AfterburnerConfigFile.Load(configPath).Plan(labels, gpus.Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AfterburnerResult(AfterburnerOutcome.Failed, $"Could not read {configPath}: {ex.Message}", exePath);
        }

        if (plan.Problem is { } problem)
            return new AfterburnerResult(AfterburnerOutcome.Mismatch, $"Afterburner's graphs were left as they are: {problem}.", exePath);

        var wasRunning = _process.IsRunning;
        if (plan.UpToDate)
        {
            if (!wasRunning)
                StartQuietly(exePath, progress);
            return new AfterburnerResult(AfterburnerOutcome.UpToDate, $"Afterburner's graphs already show {Describe(gpus)}.",
                exePath, plan.Missing, plan.Ticked, plan.Added);
        }

        if (wasRunning)
        {
            progress?.Invoke("Closing MSI Afterburner to relabel its graphs.");
            if (!await _process.CloseAsync(_closeTimeout, cancellationToken).ConfigureAwait(false))
                return new AfterburnerResult(AfterburnerOutcome.NotClosed,
                    "MSI Afterburner did not exit when asked, so its graphs were left as they are.", exePath);
        }

        try
        {
            // Afterburner may have saved its settings as it exited: plan again on the file as it is now.
            plan = AfterburnerConfigFile.Load(configPath).Plan(labels, gpus.Count);
            if (plan.Problem is { } changed)
                return new AfterburnerResult(AfterburnerOutcome.Mismatch, $"Afterburner's graphs were left as they are: {changed}.", exePath);

            if (plan.NewText is { } text)
            {
                Directory.CreateDirectory(backupDir);
                File.Copy(configPath, Path.Combine(backupDir, BackupFileName), overwrite: true);
                File.WriteAllText(configPath, text, AfterburnerConfigFile.FileEncoding);
            }

            return new AfterburnerResult(AfterburnerOutcome.Labelled, $"Afterburner's graphs now show {Describe(gpus)}.",
                exePath, plan.Missing, plan.Ticked, plan.Added);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AfterburnerResult(AfterburnerOutcome.Failed, $"Could not write {configPath}: {ex.Message}", exePath);
        }
        finally
        {
            StartQuietly(exePath, progress);
        }
    }

    /// <summary>"GTX 1080 Ti (GDDR5X)", or "GTX 690 1 (GDDR5 1), GTX 690 2 (GDDR5 2)".</summary>
    public static string Describe(IReadOnlyList<AfterburnerGpu> gpus) =>
        string.Join(", ", gpus.Select((gpu, i) =>
        {
            var number = gpus.Count > 1 ? $" {i + 1}" : string.Empty;
            return $"{gpu.Model}{number} ({AfterburnerLabels.MemoryTypeName(gpu.MemoryType)}{number})";
        }));

    private void StartQuietly(string exePath, Action<string>? progress)
    {
        try
        {
            _process.Start(exePath);
            progress?.Invoke("Started MSI Afterburner.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            progress?.Invoke($"Could not start MSI Afterburner: {ex.Message}");
        }
    }
}
