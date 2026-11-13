using GpuBenchRunner.Core.Monitoring;

namespace GpuBenchRunner.Core.Tests.Monitoring;

public class GpuReadingsTests
{
    private static readonly GpuInfo Gtx690A = new("NVIDIA GeForce GTX 690", GpuVendor.Nvidia);
    private static readonly GpuInfo Gtx690B = new("NVIDIA GeForce GTX 690", GpuVendor.Nvidia);
    private static readonly GpuInfo IntelUhd = new("Intel(R) UHD Graphics 730", GpuVendor.Intel);
    private static readonly GpuInfo AmdApu = new("AMD Radeon(TM) Graphics", GpuVendor.Amd);
    private static readonly GpuInfo Rx580 = new("AMD Radeon RX 580", GpuVendor.Amd);
    private static readonly GpuInfo ArcA750 = new("Intel(R) Arc(TM) A750 Graphics", GpuVendor.Intel);

    [Fact]
    public void Both_GPUs_of_a_dual_GPU_card_are_watched()
    {
        var watched = GpuReadings.Watched([Gtx690A, Gtx690B, IntelUhd], ["Intel(R) UHD Graphics 730"]);

        Assert.Equal(2, watched.Count);
        Assert.All(watched, g => Assert.Equal("NVIDIA GeForce GTX 690", g.Name));
    }

    [Fact]
    public void Integrated_GPUs_named_by_GPU_Z_are_skipped_whatever_the_vendor()
    {
        // An AMD APU's graphics and a discrete Radeon: only GPU-Z's dump can tell them apart.
        var watched = GpuReadings.Watched([AmdApu, Rx580], ["AMD Radeon(TM) Graphics"]);

        Assert.Equal([Rx580], watched);
    }

    [Fact]
    public void A_discrete_Intel_Arc_is_watched_when_GPU_Z_says_it_is_not_integrated()
    {
        var watched = GpuReadings.Watched([IntelUhd, ArcA750], ["Intel(R) UHD Graphics 730"]);

        Assert.Equal([ArcA750], watched);
    }

    [Fact]
    public void Without_GPU_Z_Intel_GPUs_are_skipped_next_to_NVIDIA_or_AMD()
    {
        Assert.Equal([Gtx690A, Gtx690B], GpuReadings.Watched([IntelUhd, Gtx690A, Gtx690B], null));
        Assert.Equal([IntelUhd], GpuReadings.Watched([IntelUhd], []));
    }

    [Fact]
    public void If_everything_would_be_skipped_every_GPU_is_watched()
    {
        Assert.Equal([IntelUhd], GpuReadings.Watched([IntelUhd], ["Intel(R) UHD Graphics 730"]));
    }

    [Fact]
    public void Same_named_GPUs_are_numbered_and_others_keep_their_name()
    {
        var readings = GpuReadings.Label(
        [
            ("NVIDIA GeForce GTX 690", 70f),
            ("NVIDIA GeForce GTX 1080 Ti", 60f),
            ("NVIDIA GeForce GTX 690", 75f),
        ]);

        Assert.Equal(["NVIDIA GeForce GTX 690 #1", "NVIDIA GeForce GTX 1080 Ti", "NVIDIA GeForce GTX 690 #2"], readings.Select(r => r.Label));
    }

    [Fact]
    public void A_GPU_without_a_temperature_is_dropped_but_keeps_its_number()
    {
        var readings = GpuReadings.Label([("NVIDIA GeForce GTX 690", null), ("NVIDIA GeForce GTX 690", 75f)]);

        var reading = Assert.Single(readings);
        Assert.Equal("NVIDIA GeForce GTX 690 #2", reading.Label);
    }

    [Fact]
    public void Hottest_picks_the_highest_reading_not_the_average()
    {
        var readings = GpuReadings.Label([("GPU", 60f), ("GPU", 96f)]);

        Assert.Equal(96f, GpuReadings.Hottest(readings)!.Celsius);
        Assert.Null(GpuReadings.Hottest([]));
    }
}
