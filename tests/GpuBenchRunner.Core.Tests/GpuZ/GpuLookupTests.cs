using GpuBenchRunner.Core.GpuZ;

namespace GpuBenchRunner.Core.Tests.GpuZ;

public class GpuLookupTests
{
    [Theory]
    [InlineData("GTX 1080 Ti", "https://www.techpowerup.com/gpu-specs/?q=GTX%201080%20Ti")]
    [InlineData(" RX 580 ", "https://www.techpowerup.com/gpu-specs/?q=RX%20580")]
    [InlineData("HD 6800 Series", "https://www.techpowerup.com/gpu-specs/?q=HD%206800%20Series")]
    public void The_fallback_searches_TechPowerUps_database_for_the_model(string model, string expected) =>
        Assert.Equal(expected, GpuLookup.SearchUrl(model));
}
