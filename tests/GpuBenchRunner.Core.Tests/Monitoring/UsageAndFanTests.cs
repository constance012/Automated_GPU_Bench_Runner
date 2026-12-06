using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Monitoring;

namespace GpuBenchRunner.Core.Tests.Monitoring;

public class UsageAndFanTests
{
    [Theory]
    [InlineData(34f, 1450f, 35f, "Usage 34 % · Fan 1450 RPM (35 %)")]
    [InlineData(99.6f, 1450f, null, "Usage 100 % · Fan 1450 RPM")]
    [InlineData(5f, null, 30f, "Usage 5 % · Fan 30 %")]
    [InlineData(0f, 0f, 0f, "Usage 0 % · Fan 0 RPM (0 %)")]
    [InlineData(null, null, null, "Usage — · Fan —")]
    public void Usage_and_fan_read_as_the_card_reports_them(float? load, float? rpm, float? percent, string expected) =>
        Assert.Equal(expected, new GpuReading("GTX 1080 Ti", 60, "GTX 1080 Ti", load, rpm, percent).UsageAndFan);

    [Fact]
    public void Each_GPU_keeps_its_own_load_and_fan_after_labelling()
    {
        var readings = GpuReadings.Label(
        [
            new GpuSensors("NVIDIA GeForce GTX 690", 70, 98, 2100, 55),
            new GpuSensors("NVIDIA GeForce GTX 690", 74, 97, 2150, 56),
            new GpuSensors("Passive card", null, 10),
        ]);

        Assert.Equal(["NVIDIA GeForce GTX 690 #1", "NVIDIA GeForce GTX 690 #2"], readings.Select(r => r.Label));
        Assert.Equal([98f, 97f], readings.Select(r => r.LoadPercent!.Value));
        Assert.Equal(2150f, readings[1].FanRpm);
    }

    [Fact]
    public void The_watchdogs_event_carries_every_GPU_for_the_drop_down()
    {
        var events = new List<JobEvent>();
        var source = new FixedSource(
        [
            new GpuReading("GTX 690", 70, "GTX 690 #1", 98, 2100, 55),
            new GpuReading("GTX 690", 74, "GTX 690 #2", 97, 2150, 56),
        ]);
        var watchdog = new TemperatureWatchdog(source, new WatchdogConfig(), new SyncProgress(events));

        watchdog.Check();

        var e = Assert.Single(events.OfType<TemperatureEvent>());
        Assert.Equal(("GTX 690 #2", 74f, 2), (e.GpuLabel, e.Celsius!.Value, e.GpuCount));
        Assert.Equal(["GTX 690 #1", "GTX 690 #2"], e.Readings!.Select(r => r.Label));
    }

    private sealed class FixedSource(IReadOnlyList<GpuReading> readings) : ITemperatureSource
    {
        public IReadOnlyList<GpuReading> Read() => readings;

        public void Dispose()
        {
        }
    }

    private sealed class SyncProgress(List<JobEvent> sink) : IProgress<JobEvent>
    {
        public void Report(JobEvent value) => sink.Add(value);
    }
}
