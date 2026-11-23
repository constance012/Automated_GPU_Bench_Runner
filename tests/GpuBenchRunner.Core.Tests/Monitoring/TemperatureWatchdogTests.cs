using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Monitoring;

namespace GpuBenchRunner.Core.Tests.Monitoring;

public class TemperatureWatchdogTests
{
    private static readonly WatchdogConfig Config = new() { WarnTemperatureC = 85, MaxTemperatureC = 95 };

    [Theory]
    [InlineData(null, TemperatureLevel.Unknown)]
    [InlineData(60f, TemperatureLevel.Normal)]
    [InlineData(85f, TemperatureLevel.Normal)]
    [InlineData(85.5f, TemperatureLevel.Warning)]
    [InlineData(95f, TemperatureLevel.Warning)]
    [InlineData(95.5f, TemperatureLevel.Critical)]
    public void Classify_uses_the_warning_and_abort_limits(float? celsius, TemperatureLevel expected)
    {
        Assert.Equal(expected, TemperatureWatchdog.Classify(celsius, Config));
    }

    [Fact]
    public void Above_the_limit_aborts_the_running_job_once()
    {
        var source = new FakeSource(97);
        var watchdog = new TemperatureWatchdog(source, Config);
        var reasons = new List<string>();
        watchdog.SetJob(reasons.Add);

        watchdog.Check();
        watchdog.Check();

        var reason = Assert.Single(reasons);
        Assert.Contains("97 °C", reason);
        Assert.Contains("95 °C", reason);
    }

    [Fact]
    public void Warning_range_reports_but_does_not_abort()
    {
        var events = new List<JobEvent>();
        var watchdog = new TemperatureWatchdog(new FakeSource(90), Config, new SyncProgress(events));
        var aborted = false;
        watchdog.SetJob(_ => aborted = true);

        watchdog.Check();
        watchdog.Check();

        Assert.False(aborted);
        Assert.Equal(2, events.OfType<TemperatureEvent>().Count(e => e.Level == TemperatureLevel.Warning));
        Assert.Single(events.OfType<ConsoleEvent>(), e => e.Level == ConsoleLevel.Warning);
    }

    [Fact]
    public void No_job_means_no_abort_but_the_reading_is_still_reported()
    {
        var events = new List<JobEvent>();
        var watchdog = new TemperatureWatchdog(new FakeSource(99), Config, new SyncProgress(events));

        Assert.Equal(TemperatureLevel.Critical, watchdog.Check());
        Assert.Empty(events.OfType<ConsoleEvent>());
        Assert.Single(events.OfType<TemperatureEvent>());
    }

    [Fact]
    public void A_failing_sensor_is_logged_not_thrown()
    {
        var events = new List<JobEvent>();
        var watchdog = new TemperatureWatchdog(new FakeSource { Throws = true }, Config, new SyncProgress(events));

        Assert.Equal(TemperatureLevel.Unknown, watchdog.Check());
        Assert.Contains(events.OfType<ConsoleEvent>(), e => e.Message.Contains("Could not read"));
    }

    [Fact]
    public void The_hottest_of_two_GPUs_aborts_even_when_the_first_is_cool()
    {
        // A GTX 690: two GPUs with the same name; the second die runs hotter.
        var events = new List<JobEvent>();
        var source = new FakeSource(("NVIDIA GeForce GTX 690", 70f), ("NVIDIA GeForce GTX 690", 97f));
        var watchdog = new TemperatureWatchdog(source, Config, new SyncProgress(events));
        var reasons = new List<string>();
        watchdog.SetJob(reasons.Add);

        Assert.Equal(TemperatureLevel.Critical, watchdog.Check());

        var reason = Assert.Single(reasons);
        Assert.Contains("NVIDIA GeForce GTX 690 #2", reason);
        Assert.Contains("hottest of 2 GPUs", reason);
        Assert.Contains("97 °C", reason);
        var reading = Assert.Single(events.OfType<TemperatureEvent>());
        Assert.Equal(97f, reading.Celsius);
        Assert.Equal("NVIDIA GeForce GTX 690 #2", reading.GpuLabel);
        Assert.Equal(2, reading.GpuCount);
    }

    [Fact]
    public void Two_cool_GPUs_report_the_hotter_one_and_do_not_abort()
    {
        var events = new List<JobEvent>();
        var source = new FakeSource(("NVIDIA GeForce GTX 1080 Ti", 64f), ("NVIDIA GeForce GTX 750", 41f));
        var watchdog = new TemperatureWatchdog(source, Config, new SyncProgress(events));
        var aborted = false;
        watchdog.SetJob(_ => aborted = true);

        Assert.Equal(TemperatureLevel.Normal, watchdog.Check());

        Assert.False(aborted);
        var reading = Assert.Single(events.OfType<TemperatureEvent>());
        Assert.Equal(64f, reading.Celsius);
        Assert.Equal("NVIDIA GeForce GTX 1080 Ti", reading.GpuLabel);
    }

    [Fact]
    public void A_single_GPU_message_keeps_the_short_wording()
    {
        var events = new List<JobEvent>();
        var watchdog = new TemperatureWatchdog(new FakeSource(90), Config, new SyncProgress(events));
        watchdog.SetJob(_ => { });

        watchdog.Check();

        var warning = Assert.Single(events.OfType<ConsoleEvent>());
        Assert.StartsWith("GPU at 90 °C", warning.Message);
    }

    [Fact]
    public void A_job_warns_once_with_a_warning_event_for_the_sound()
    {
        var events = new List<JobEvent>();
        var watchdog = new TemperatureWatchdog(new FakeSource(90), Config, new SyncProgress(events));
        watchdog.SetJob(_ => { });

        watchdog.Check();
        watchdog.Check();

        Assert.Equal(90f, Assert.Single(events.OfType<TemperatureWarningEvent>()).Celsius);
    }

    [Fact]
    public void No_warning_event_without_a_job()
    {
        var events = new List<JobEvent>();
        var watchdog = new TemperatureWatchdog(new FakeSource(90), Config, new SyncProgress(events));

        watchdog.Check();

        Assert.Empty(events.OfType<TemperatureWarningEvent>());
    }

    [Fact]
    public void No_sensor_reports_unknown()
    {
        var events = new List<JobEvent>();
        var watchdog = new TemperatureWatchdog(new FakeSource(), Config, new SyncProgress(events));

        Assert.Equal(TemperatureLevel.Unknown, watchdog.Check());
        var reading = Assert.Single(events.OfType<TemperatureEvent>());
        Assert.Null(reading.Celsius);
        Assert.Equal(0, reading.GpuCount);
    }

    private sealed class FakeSource(params (string Name, float? Celsius)[] gpus) : ITemperatureSource
    {
        public FakeSource(float? celsius)
            : this(("Fake GPU", celsius))
        {
        }

        public bool Throws { get; init; }

        public IReadOnlyList<GpuReading> Read() =>
            Throws ? throw new InvalidOperationException("sensor gone") : GpuReadings.Label(gpus);

        public void Dispose()
        {
        }
    }

    private sealed class SyncProgress(List<JobEvent> sink) : IProgress<JobEvent>
    {
        public void Report(JobEvent value) => sink.Add(value);
    }
}
