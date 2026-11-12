using GpuBenchRunner.Core.Steps;

namespace GpuBenchRunner.Core.Tests.Steps;

public class FurMarkStepTests
{
    [Theory]
    [InlineData("Geeks3D FurMark 2.11.0.4 - [ FurMark (GL) ] - 60 FPS, 16.755ms - NVIDIA GeForce GTX 1080 Ti/PCIe/SSE2", true)]
    [InlineData("Geeks3D FurMark 2.11.0.4 - [ FurMark (GL) ] - 1234 fps", true)]
    [InlineData("Geeks3D FurMark 2.11.0.4 - [ FurMark (GL) ] - 0 FPS, 0.001ms - NVIDIA GeForce GTX 1080 Ti/PCIe/SSE2", false)]
    [InlineData("Geeks3D FurMark 2.11.0.4 - [ FurMark (GL) ]", false)]
    [InlineData("", false)]
    public void Rendering_is_detected_from_the_frame_rate_in_the_title(string title, bool expected)
    {
        Assert.Equal(expected, FurMarkStep.IsRendering(title));
    }

    [Theory]
    [InlineData(false, "--vsync 0")]
    [InlineData(true, "--vsync 1")]
    public void VSync_setting_becomes_a_FurMark_argument(bool vsync, string expected)
    {
        Assert.Equal(expected, FurMarkStep.OptionArgs(new GpuBenchRunner.Core.Config.StepConfig { Vsync = vsync }));
    }

    [Fact]
    public void Example_config_runs_FurMark_at_1080p_with_VSync_off()
    {
        var config = GpuBenchRunner.Core.Config.ConfigLoader.LoadFile(
            Path.Combine(AppContext.BaseDirectory, "config", GpuBenchRunner.Core.Config.ConfigLoader.ExampleFileName));
        var furmark = config.GetStep("furmark")!;

        Assert.Equal("--demo furmark-gl --width 1920 --height 1080", furmark.Args);
        Assert.False(furmark.Vsync);
    }
}
