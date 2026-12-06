using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Tests.Config;

public sealed class StepSetsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void The_six_ready_made_sets_tick_these_steps()
    {
        Assert.Equal(["Full", "Quick check", "Functional", "Benchmark check", "Temperature check", "None"], StepSets.BuiltIn.Select(s => s.Name));
        Assert.Equal(["gpuz", "furmark", "occt", "heaven", "game"], Steps("Full"));
        Assert.Equal(["gpuz", "game"], Steps("Quick check"));
        Assert.Equal(["gpuz", "occt", "heaven"], Steps("Functional"));
        Assert.Equal(["gpuz", "heaven", "game"], Steps("Benchmark check"));
        Assert.Equal(["furmark"], Steps("Temperature check"));
        Assert.Empty(Steps("None"));

        // Every ready-made set names only steps the example config has.
        var ids = ConfigLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName)).Steps.Select(s => s.Id).ToList();
        Assert.All(StepSets.BuiltIn.SelectMany(s => s.Steps), id => Assert.Contains(id, ids));
    }

    [Fact]
    public void The_ticks_show_the_set_they_match_in_any_order_or_none()
    {
        var sets = StepSets.All([new StepSet("Heaven only", ["heaven"])]);

        Assert.Equal("Functional", StepSets.Matching(sets, ["heaven", "GPUZ", "occt"])?.Name);
        Assert.Equal("None", StepSets.Matching(sets, [])?.Name);
        Assert.Equal("Heaven only", StepSets.Matching(sets, ["heaven"])?.Name);
        Assert.Null(StepSets.Matching(sets, ["gpuz", "furmark"]));
    }

    [Fact]
    public void Own_sets_are_saved_replaced_by_name_and_read_back()
    {
        var own = StepSets.WithOwn([], new StepSet(" Heaven only ", ["heaven"]));
        own = StepSets.WithOwn(own, new StepSet("Quick + FurMark", ["gpuz", "furmark"]));
        own = StepSets.WithOwn(own, new StepSet("heaven ONLY", ["heaven", "game"]));
        StepSets.SaveOwn(_dir, own);

        var loaded = StepSets.LoadOwn(_dir);

        Assert.Equal(["Quick + FurMark", "heaven ONLY"], loaded.Select(s => s.Name));
        Assert.Equal(["heaven", "game"], loaded[1].Steps);
        Assert.Empty(StepSets.LoadOwn(Path.Combine(_dir, "none")));
    }

    [Theory]
    [InlineData("Full")]
    [InlineData(" none ")]
    [InlineData("  ")]
    public void A_ready_made_name_or_no_name_is_refused(string name) =>
        Assert.Throws<ArgumentException>(() => StepSets.WithOwn([], new StepSet(name, ["gpuz"])));

    private static IReadOnlyList<string> Steps(string name) => StepSets.BuiltIn.Single(s => s.Name == name).Steps;
}
