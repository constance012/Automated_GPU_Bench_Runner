using GpuBenchRunner.Core.Afterburner;

namespace GpuBenchRunner.Core.Tests.Afterburner;

public class AfterburnerConfigFileTests
{
    internal static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Afterburner", name);

    internal static string Fixture(string name) => File.ReadAllText(FixturePath(name), AfterburnerConfigFile.FileEncoding);

    private static readonly AfterburnerGpu Gtx1080Ti = new("GTX 1080 Ti", "GDDR5X (Micron)");
    private static readonly AfterburnerGpu Gtx690 = new("GTX 690", "GDDR5");

    private static AfterburnerPlan Plan(string fixture, params AfterburnerGpu[] gpus) =>
        AfterburnerConfigFile.Parse(Fixture(fixture)).Plan(AfterburnerLabels.For(gpus), gpus.Length);

    [Fact]
    public void One_GPU_gets_its_group_names_and_its_graphs_go_to_the_top()
    {
        var plan = Plan("single_gpu.cfg", Gtx1080Ti);
        var file = AfterburnerConfigFile.Parse(plan.NewText!);

        Assert.Null(plan.Problem);
        Assert.Equal(
            ["GPU temperature", "GPU usage", "Core clock", "Power", "GPU voltage", "Memory usage", "Memory clock",
             "CPU temperature", "CPU usage", "RAM usage", "Framerate", "FB usage", "Memory usage \\ process"],
            file.Sources);
        Assert.Equal("GTX 1080 Ti", file.GroupOf("GPU usage"));
        Assert.Equal("GDDR5X", file.GroupOf("Memory usage"));
        Assert.Equal("GDDR5X", file.GroupOf("Memory clock"));
        Assert.Equal(["GPU usage", "Memory clock"], plan.Changed.Select(c => c.Source)); // Memory usage was GDDR5X already
    }

    [Fact]
    public void Graphs_that_are_not_ours_keep_their_group_and_every_other_line_stays()
    {
        var before = Fixture("single_gpu.cfg");
        var after = Plan("single_gpu.cfg", Gtx1080Ti).NewText!;
        var file = AfterburnerConfigFile.Parse(after);

        Assert.Equal("i7 6700K", file.GroupOf("CPU temperature"));
        Assert.Equal("GTX 690 1", file.GroupOf("GPU1 temperature")); // an earlier card's section: not listed now
        Assert.Contains("\r\n", after);
        Assert.EndsWith("\r\n", after);

        var changed = before.Split("\r\n").Zip(after.Split("\r\n")).Count(p => p.First != p.Second);
        Assert.Equal(3, changed); // Sources= and two Group= lines
        Assert.Equal(before.Split("\r\n").Length, after.Split("\r\n").Length);
    }

    [Fact]
    public void A_listed_graph_without_a_section_is_moved_but_reported()
    {
        var plan = Plan("single_gpu.cfg", Gtx1080Ti);

        Assert.Equal(["GPU voltage"], plan.Missing);
        Assert.Null(AfterburnerConfigFile.Parse(plan.NewText!).GroupOf("GPU voltage"));
    }

    [Fact]
    public void A_file_already_labelled_needs_no_change()
    {
        var labelled = Plan("single_gpu.cfg", Gtx1080Ti).NewText!;

        var again = AfterburnerConfigFile.Parse(labelled).Plan(AfterburnerLabels.For([Gtx1080Ti]), 1);

        Assert.True(again.UpToDate);
        Assert.Null(again.NewText);
        Assert.Empty(again.Changed);
    }

    [Fact]
    public void Two_GPUs_get_numbered_groups_GPU_lines_first_all_ticked()
    {
        var plan = Plan("dual_gpu.cfg", Gtx690, Gtx690);
        var after = plan.NewText!;
        var file = AfterburnerConfigFile.Parse(after);

        Assert.Equal(
            ["GPU1 temperature", "GPU1 usage", "GPU1 core clock", "GPU1 power", "GPU1 voltage",
             "GPU2 temperature", "GPU2 usage", "GPU2 core clock", "GPU2 power", "GPU2 voltage",
             "GPU1 memory usage", "GPU1 memory clock", "GPU2 memory usage", "GPU2 memory clock",
             "CPU temperature", "CPU usage", "RAM usage", "Framerate", "GPU1 power percent", "GPU2 power percent"],
            file.Sources);
        Assert.Contains(",+GPU2 voltage,", after);
        Assert.DoesNotContain("GPU2 voltage,-", after);
        Assert.Equal("GDDR5 1", file.GroupOf("GPU1 memory clock"));
        Assert.Equal("GDDR5 2", file.GroupOf("GPU2 memory usage"));
        Assert.Equal("GTX 690 2", file.GroupOf("GPU2 power"));
        Assert.Equal("GTX 760", file.GroupOf("GPU temperature")); // the single-GPU section from an earlier card
        Assert.Equal(4, plan.Changed.Count);
        Assert.Empty(plan.Missing);
    }

    [Fact]
    public void A_graph_the_card_lacks_is_skipped()
    {
        var text = Fixture("single_gpu.cfg").Replace("+Power,", string.Empty);

        var plan = AfterburnerConfigFile.Parse(text).Plan(AfterburnerLabels.For([new AfterburnerGpu("GT 730", "DDR3")]), 1);

        Assert.Contains("Power", plan.Missing);
        Assert.Equal("DDR3", AfterburnerConfigFile.Parse(plan.NewText!).GroupOf("Memory clock"));
    }

    [Theory]
    [InlineData("single_gpu.cfg", 2, "GPU-Z found 2 GPUs, but Afterburner lists none of its graphs (such as \"GPU1 temperature\"; its ticked graphs are for 1 GPU)")]
    [InlineData("dual_gpu.cfg", 1, "GPU-Z found 1 GPU, but Afterburner lists none of its graphs (such as \"GPU temperature\"; its ticked graphs are for 2 GPUs)")]
    public void Afterburner_listing_none_of_the_GPUs_graphs_changes_nothing(string fixture, int gpus, string problem)
    {
        var plan = Plan(fixture, Enumerable.Repeat(Gtx690, gpus).ToArray());

        Assert.StartsWith(problem, plan.Problem);
        Assert.Null(plan.NewText);
        Assert.False(plan.UpToDate);
    }

    [Fact]
    public void An_unticked_graph_is_labelled_ticked_and_reported()
    {
        var plan = Plan("dual_gpu.cfg", Gtx690, Gtx690);
        var after = plan.NewText!;

        Assert.Equal(["GPU2 voltage"], plan.Ticked);
        Assert.Equal("GTX 690 2", AfterburnerConfigFile.Parse(after).GroupOf("GPU2 voltage"));
        Assert.Contains("+GPU2 voltage", after);
        Assert.DoesNotContain("-GPU2 voltage", after);
        Assert.Single(AfterburnerConfigFile.Parse(after).Sources, s => s == "GPU2 voltage");
    }

    [Fact]
    public void Only_an_unticked_graph_is_still_a_change()
    {
        var labelled = Plan("single_gpu.cfg", Gtx1080Ti).NewText!.Replace("+GPU usage,", "-GPU usage,");

        var plan = AfterburnerConfigFile.Parse(labelled).Plan(AfterburnerLabels.For([Gtx1080Ti]), 1);

        Assert.False(plan.UpToDate);
        Assert.Empty(plan.Changed);
        Assert.Equal(["GPU usage"], plan.Ticked);
        Assert.Contains("Sources=+GPU temperature,+GPU usage,", plan.NewText);
    }

    [Fact]
    public void Graphs_of_a_card_that_was_in_the_PC_before_stay_below_ours()
    {
        // After a swap Afterburner may still list the earlier card's graphs, unticked; they no longer block the labels.
        var text = Fixture("single_gpu.cfg").Replace(
            "+FB usage,-Memory usage \\ process",
            "+FB usage,-Memory usage \\ process,-GPU1 temperature,-GPU2 temperature,-GPU1 voltage,-GPU2 voltage");

        var plan = AfterburnerConfigFile.Parse(text).Plan(AfterburnerLabels.For([Gtx1080Ti]), 1);
        var file = AfterburnerConfigFile.Parse(plan.NewText!);

        Assert.Null(plan.Problem);
        Assert.Equal(1, plan.AfterburnerGpuCount); // only ticked graphs count
        Assert.Equal(["GPU temperature", "GPU usage", "Core clock", "Power", "GPU voltage", "Memory usage", "Memory clock"], file.Sources.Take(7));
        Assert.Equal(["GPU1 temperature", "GPU2 temperature", "GPU1 voltage", "GPU2 voltage"], file.Sources.TakeLast(4));
        Assert.EndsWith(",-GPU1 temperature,-GPU2 temperature,-GPU1 voltage,-GPU2 voltage", plan.NewText!.Split("\r\n").Single(l => l.StartsWith("Sources=")));
        Assert.Equal("GTX 690 1", file.GroupOf("GPU1 temperature"));
    }

    [Fact]
    public void Ticked_graphs_of_another_GPU_count_do_not_block_ours_either()
    {
        var text = Fixture("single_gpu.cfg").Replace("+FB usage,", "+FB usage,+GPU1 temperature,+GPU2 temperature,");

        var plan = AfterburnerConfigFile.Parse(text).Plan(AfterburnerLabels.For([Gtx1080Ti]), 1);

        Assert.Null(plan.Problem);
        Assert.Equal("GDDR5X", AfterburnerConfigFile.Parse(plan.NewText!).GroupOf("Memory clock"));
    }

    [Fact]
    public void A_file_without_a_graph_list_changes_nothing()
    {
        var plan = AfterburnerConfigFile.Parse("[Settings]\r\nStartMinimized=1\r\n").Plan(AfterburnerLabels.For([Gtx1080Ti]), 1);

        Assert.NotNull(plan.Problem);
        Assert.Null(plan.NewText);
    }
}
