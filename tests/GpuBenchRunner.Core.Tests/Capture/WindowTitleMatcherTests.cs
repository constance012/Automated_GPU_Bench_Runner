using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Tests.Capture;

public class WindowTitleMatcherTests
{
    [Theory]
    [InlineData("TechPowerUp GPU-Z 2.60.0", "TechPowerUp GPU-Z", WindowMatchMode.Contains, true)]
    [InlineData("techpowerup gpu-z", "TechPowerUp GPU-Z", WindowMatchMode.Contains, true)]
    [InlineData("TechPowerUp GPU-Z 2.60.0", "TechPowerUp GPU-Z", WindowMatchMode.Equals, false)]
    [InlineData(" TechPowerUp GPU-Z ", "TechPowerUp GPU-Z", WindowMatchMode.Equals, true)]
    [InlineData("Unigine Heaven Benchmark 4.0", @"^Unigine Heaven", WindowMatchMode.Regex, true)]
    [InlineData("Heaven launcher", @"^Unigine Heaven", WindowMatchMode.Regex, false)]
    [InlineData("", "GPU-Z", WindowMatchMode.Contains, false)]
    [InlineData(null, "GPU-Z", WindowMatchMode.Contains, false)]
    public void Matches_by_mode(string? title, string pattern, WindowMatchMode mode, bool expected)
    {
        Assert.Equal(expected, WindowTitleMatcher.IsMatch(title, pattern, mode));
    }
}
