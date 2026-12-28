using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Tests.Config;

public class RunTimerTests
{
    private static readonly CardInfo Card = new("Galax", "GTX 750", "Slim", "OC");

    [Theory]
    [InlineData(0, 10)] // not set
    [InlineData(600, 10)]
    [InlineData(60, 1)]
    [InlineData(30, 1)]
    [InlineData(90, 2)]
    [InlineData(999_999, 999)]
    public void The_box_shows_whole_minutes_from_1(int seconds, int minutes) =>
        Assert.Equal(minutes, RunTimer.Minutes(new StepConfig { DurationSeconds = seconds }));

    [Theory]
    [InlineData(1, 60)]
    [InlineData(25, 1500)]
    [InlineData(0, 60)]
    public void Picked_minutes_become_the_steps_timer(int minutes, int seconds)
    {
        var step = new StepConfig();
        RunTimer.SetMinutes(step, minutes);

        Assert.Equal(seconds, step.DurationSeconds);
        Assert.Equal(TimeSpan.FromSeconds(seconds), RunTimer.Of(step));
    }

    [Fact]
    public void Example_runs_FurMark_and_OCCT_for_10_minutes()
    {
        var config = ConfigLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName));

        Assert.Equal(10, RunTimer.Minutes(config.GetStep("furmark")!));
        Assert.Equal(10, RunTimer.Minutes(config.GetStep("occt")!));
    }

    [Theory]
    [InlineData(1, "Galax_GTX_750_Slim_OC_FurMark_1_Mins.png")]
    [InlineData(10, "Galax_GTX_750_Slim_OC_FurMark_10_Mins.png")]
    [InlineData(25, "Galax_GTX_750_Slim_OC_FurMark_25_Mins.png")]
    public void FurMarks_file_name_follows_the_minutes(int minutes, string expected)
    {
        var step = ConfigLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName)).GetStep("furmark")!;
        RunTimer.SetMinutes(step, minutes);

        Assert.Equal(expected, Path.GetFileName(step.BuildOutputPath(Card)));
    }

    [Fact]
    public void Minutes_are_blank_for_a_step_without_a_timer()
    {
        var step = new StepConfig { Id = "x", LocalFolder = @"D:\x", FileNameTemplate = "{brand}_{minutes}_x" };
        Assert.Equal("Galax_x.png", step.BuildRelativeOutputPath(Card));
    }
}
