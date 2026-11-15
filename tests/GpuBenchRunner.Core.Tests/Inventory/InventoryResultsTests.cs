using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Inventory;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.Core.Tests.Inventory;

public class InventoryResultsTests
{
    private const StepResult P = StepResult.Passed;
    private const StepResult F = StepResult.Failed;
    private const StepResult N = StepResult.NotRun;

    private static JobResult Job(JobOutcome outcome, params (string Id, StepResult Result)[] steps) =>
        new(outcome, "", []) { Steps = steps.ToDictionary(s => s.Id, s => s.Result, StringComparer.OrdinalIgnoreCase) };

    [Fact]
    public void A_full_passing_job_ticks_everything_and_makes_the_card_fully_functional()
    {
        var results = InventoryResults.From(Job(JobOutcome.Passed, ("gpuz", P), ("furmark", P), ("occt", P), ("heaven", P)))!;

        Assert.All(results.Steps.Values, Assert.True);
        Assert.Equal(4, results.Steps.Count);
        Assert.True(results.Cleaned);
        Assert.True(results.Stable);
        Assert.Equal("Fully Functional", results.Condition);
    }

    [Fact]
    public void Stable_does_not_need_FurMark()
    {
        // Passive cards skip FurMark; it is not one of the three stability steps.
        var results = InventoryResults.From(Job(JobOutcome.Passed, ("gpuz", P), ("occt", P), ("heaven", P)))!;

        Assert.False(results.Steps.ContainsKey("furmark"));
        Assert.True(results.Stable);
    }

    [Fact]
    public void A_failed_FurMark_unticks_Stress_Test_but_the_card_stays_stable()
    {
        var results = InventoryResults.From(Job(JobOutcome.Passed, ("gpuz", P), ("furmark", F), ("occt", P), ("heaven", P)))!;

        Assert.False(results.Steps["furmark"]);
        Assert.True(results.Stable);
    }

    [Fact]
    public void VRAM_errors_untick_VRAM_Test_and_make_the_card_unstable()
    {
        var results = InventoryResults.From(Job(JobOutcome.Passed, ("gpuz", P), ("furmark", P), ("occt", F), ("heaven", P)))!;

        Assert.False(results.Steps["occt"]);
        Assert.False(results.Stable);
        Assert.Equal("Unstable", results.Condition);
    }

    [Fact]
    public void After_a_crash_steps_that_passed_still_tick_and_steps_not_reached_are_left_alone()
    {
        var results = InventoryResults.From(Job(JobOutcome.Failed, ("gpuz", P), ("furmark", P), ("occt", F), ("heaven", N)))!;

        Assert.Equal(new Dictionary<string, bool> { ["gpuz"] = true, ["furmark"] = true, ["occt"] = false }, results.Steps);
        Assert.False(results.Stable);
        Assert.Equal("Unstable", results.Condition);
    }

    [Fact]
    public void A_watchdog_abort_is_written_like_a_failure()
    {
        var results = InventoryResults.From(Job(JobOutcome.Aborted, ("gpuz", P), ("furmark", F), ("occt", N), ("heaven", N)));

        Assert.NotNull(results);
        Assert.False(results.Steps["furmark"]);
        Assert.False(results.Stable);
    }

    [Fact]
    public void A_cancelled_job_writes_nothing()
    {
        Assert.Null(InventoryResults.From(Job(JobOutcome.Cancelled, ("gpuz", P), ("furmark", F))));
    }

    [Theory]
    [InlineData("gpuz", "occt")]
    [InlineData("gpuz", "heaven")]
    [InlineData("occt", "heaven")]
    public void Without_all_three_stability_steps_Stable_and_the_condition_are_left_alone(string first, string second)
    {
        // A partial re-test after a repair must not mark the card Unstable.
        var results = InventoryResults.From(Job(JobOutcome.Failed, (first, P), (second, F)))!;

        Assert.Null(results.Stable);
        Assert.Null(results.Condition);
        Assert.False(results.Steps[second]);
    }

    [Fact]
    public void Description_lists_every_cell_written()
    {
        var results = InventoryResults.From(Job(JobOutcome.Passed, ("gpuz", P), ("occt", F), ("heaven", P)))!;

        Assert.Equal(
            "POST? ticked, VRAM Test? unticked, Benchmark? ticked, Cleaned? ticked, Stable? unticked, Overall Condition Unstable",
            results.Describe(new InventoryColumns()));
    }

    [Theory]
    [InlineData("Unknown", false)]
    [InlineData("Fully Functional", false)]
    [InlineData("fully functional", false)]
    [InlineData("", false)]
    [InlineData("Unstable", true)]
    [InlineData("Artifacting", true)]
    [InlineData("Pending Repairs", true)]
    public void Defective_means_any_condition_but_unknown_or_fully_functional(string condition, bool defective)
    {
        Assert.Equal(defective, InventoryValues.IsDefective(condition));
    }
}
