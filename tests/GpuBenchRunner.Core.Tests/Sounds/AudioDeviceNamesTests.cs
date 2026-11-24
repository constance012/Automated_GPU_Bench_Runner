using GpuBenchRunner.Core.Sounds;

namespace GpuBenchRunner.Core.Tests.Sounds;

public class AudioDeviceNamesTests
{
    [Theory]
    [InlineData("SAMSUNG (NVIDIA High Definition Audio)", "SAMSUNG")]
    [InlineData("LG TV SSCR2 (AMD High Definition Audio Device)", "LG TV SSCR2")]
    [InlineData("Speakers (Realtek(R) Audio)", "Speakers")]
    [InlineData("Speakers", "Speakers")]
    [InlineData("(Odd name)", "(Odd name)")]
    [InlineData("  BenQ GW2480 (Intel(R) Display Audio)  ", "BenQ GW2480")]
    public void The_driver_part_is_dropped(string friendlyName, string expected) =>
        Assert.Equal(expected, AudioDeviceNames.WithoutDriver(friendlyName));

    [Fact]
    public void The_TV_is_found_behind_another_card()
    {
        string[] devices = ["Speakers (Realtek(R) Audio)", "SAMSUNG (AMD High Definition Audio Device)"];

        Assert.Equal("SAMSUNG (AMD High Definition Audio Device)", AudioDeviceNames.Find("samsung", devices));
    }

    [Fact]
    public void A_missing_device_or_Windows_default_finds_none()
    {
        string[] devices = ["Speakers (Realtek(R) Audio)"];

        Assert.Null(AudioDeviceNames.Find("SAMSUNG", devices));
        Assert.Null(AudioDeviceNames.Find(string.Empty, devices));
    }
}
