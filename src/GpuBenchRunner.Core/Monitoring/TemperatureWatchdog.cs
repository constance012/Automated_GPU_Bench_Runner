using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.Core.Monitoring;

/// <summary>Reads GPU temperatures. The app plugs in LibreHardwareMonitor; tests use a fake.</summary>
public interface ITemperatureSource : IDisposable
{
    /// <summary>
    /// The core temperature of every watched GPU (see <see cref="GpuReadings.Watched"/>), labelled with
    /// <see cref="GpuReadings.Label"/>. Empty when no GPU has a temperature sensor.
    /// </summary>
    IReadOnlyList<GpuReading> Read();
}

public enum TemperatureLevel
{
    Unknown,
    Normal,
    Warning,
    Critical,
}

/// <summary>
/// A temperature reading for the UI: the hottest watched GPU (<paramref name="GpuLabel"/>) and how many GPUs were read.
/// </summary>
/// <paramref name="Readings"/> has every watched GPU, for the form's GPU drop-down and its usage and fan line.
public sealed record TemperatureEvent(float? Celsius, TemperatureLevel Level, string? GpuLabel = null, int GpuCount = 0, IReadOnlyList<GpuReading>? Readings = null) : JobEvent;

/// <summary>A job's GPU went above the warning temperature: reported once per job, with the console warning.</summary>
public sealed record TemperatureWarningEvent(float Celsius) : JobEvent;

/// <summary>
/// Polls the GPU temperatures every <c>pollSeconds</c> and reports the hottest GPU's. Above <c>warnTemperatureC</c> the
/// UI shows a warning; above <c>maxTemperatureC</c> it calls the abort handler of the running job (once per job). With
/// several GPUs (SLI, a dual-GPU card) the hottest one decides, so one hot die is never hidden.
/// </summary>
public sealed class TemperatureWatchdog(ITemperatureSource source, WatchdogConfig config, IProgress<JobEvent>? events = null)
{
    private Action<string>? _abortJob;
    private bool _warnedThisJob;

    public static TemperatureLevel Classify(float? celsius, WatchdogConfig config) => celsius switch
    {
        null => TemperatureLevel.Unknown,
        _ when celsius > config.MaxTemperatureC => TemperatureLevel.Critical,
        _ when celsius > config.WarnTemperatureC => TemperatureLevel.Warning,
        _ => TemperatureLevel.Normal,
    };

    /// <summary>Arms the abort for a job; pass null when the job ends.</summary>
    public void SetJob(Action<string>? abortJob)
    {
        _abortJob = abortJob;
        _warnedThisJob = false;
    }

    /// <summary>One poll: read, report, warn or abort. Returns the level.</summary>
    public TemperatureLevel Check()
    {
        IReadOnlyList<GpuReading> readings;
        try
        {
            readings = source.Read();
        }
        catch (Exception ex)
        {
            Log(ConsoleLevel.Warning, $"Could not read the GPU temperature: {ex.Message}");
            readings = [];
        }

        var hottest = GpuReadings.Hottest(readings);
        var celsius = hottest?.Celsius;
        var level = config.Enabled ? Classify(celsius, config) : TemperatureLevel.Unknown;
        events?.Report(new TemperatureEvent(celsius, level, hottest?.Label, readings.Count, readings));

        if (_abortJob is null)
            return level;

        if (level == TemperatureLevel.Critical)
        {
            var abort = _abortJob;
            _abortJob = null;
            var reason = $"{Describe(hottest!, readings.Count)} at {celsius:0} °C is above the {config.MaxTemperatureC} °C limit.";
            Log(ConsoleLevel.Error, reason + " Aborting the job.");
            abort(reason);
        }
        else if (level == TemperatureLevel.Warning && !_warnedThisJob)
        {
            _warnedThisJob = true;
            Log(ConsoleLevel.Warning, $"{Describe(hottest!, readings.Count)} at {celsius:0} °C is above {config.WarnTemperatureC} °C. The job continues; it aborts above {config.MaxTemperatureC} °C.");
            events?.Report(new TemperatureWarningEvent(celsius!.Value));
        }

        return level;
    }

    /// <summary>Polls until cancelled. Exceptions from a single read are logged, not thrown.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, config.PollSeconds));
        using var timer = new PeriodicTimer(interval);
        Check();
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                Check();
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
    }

    /// <summary>"GPU" for a single GPU; "NVIDIA GeForce GTX 690 #2 (hottest of 2 GPUs)" with several.</summary>
    private static string Describe(GpuReading hottest, int count) =>
        count > 1 ? $"{hottest.Label} (hottest of {count} GPUs)" : "GPU";

    private void Log(ConsoleLevel level, string message) =>
        events?.Report(new ConsoleEvent(DateTime.Now, level, "watchdog", message));
}
