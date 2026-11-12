using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.Core.Monitoring;

/// <summary>Reads the GPU temperature. The app plugs in LibreHardwareMonitor; tests use a fake.</summary>
public interface ITemperatureSource : IDisposable
{
    /// <summary>Name of the GPU being read, e.g. "NVIDIA GeForce GTX 1080 Ti", or null before the first read.</summary>
    string? GpuName { get; }

    /// <summary>Current GPU core temperature in °C, or null when no sensor is available.</summary>
    float? ReadCelsius();
}

public enum TemperatureLevel
{
    Unknown,
    Normal,
    Warning,
    Critical,
}

/// <summary>A temperature reading for the UI.</summary>
public sealed record TemperatureEvent(float? Celsius, TemperatureLevel Level) : JobEvent;

/// <summary>
/// Polls the GPU temperature every <c>pollSeconds</c> and reports it. Above <c>warnTemperatureC</c> the UI shows a
/// warning; above <c>maxTemperatureC</c> it calls the abort handler of the running job (once per job).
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
        float? celsius;
        try
        {
            celsius = source.ReadCelsius();
        }
        catch (Exception ex)
        {
            Log(ConsoleLevel.Warning, $"Could not read the GPU temperature: {ex.Message}");
            celsius = null;
        }

        var level = config.Enabled ? Classify(celsius, config) : TemperatureLevel.Unknown;
        events?.Report(new TemperatureEvent(celsius, level));

        if (_abortJob is null)
            return level;

        if (level == TemperatureLevel.Critical)
        {
            var abort = _abortJob;
            _abortJob = null;
            var reason = $"GPU at {celsius:0} °C is above the {config.MaxTemperatureC} °C limit.";
            Log(ConsoleLevel.Error, reason + " Aborting the job.");
            abort(reason);
        }
        else if (level == TemperatureLevel.Warning && !_warnedThisJob)
        {
            _warnedThisJob = true;
            Log(ConsoleLevel.Warning, $"GPU at {celsius:0} °C is above {config.WarnTemperatureC} °C. The job continues; it aborts above {config.MaxTemperatureC} °C.");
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

    private void Log(ConsoleLevel level, string message) =>
        events?.Report(new ConsoleEvent(DateTime.Now, level, "watchdog", message));
}
