using GpuBenchRunner.Core.Afterburner;
using GpuBenchRunner.Core.GpuZ;

namespace GpuBenchRunner.Core.Tests.Afterburner;

public class AfterburnerLabelsTests
{
    [Fact]
    public void Relabel_names_every_GPU_after_the_forms_model_and_keeps_the_memory()
    {
        var gpus = AfterburnerGpu.WithModel(
            [new AfterburnerGpu("HD 6800 Series", "GDDR5 (Hynix)"), new AfterburnerGpu("HD 6800 Series", "GDDR5 (Elpida)")],
            "  HD 6990 ");

        Assert.Equal([new AfterburnerGpu("HD 6990", "GDDR5 (Hynix)"), new AfterburnerGpu("HD 6990", "GDDR5 (Elpida)")], gpus);
        Assert.Equal("HD 6990 1", AfterburnerLabels.For(gpus)[0].Group);
    }

    [Fact]
    public void One_GPU_uses_Afterburners_single_GPU_names_GPU_line_first()
    {
        var labels = AfterburnerLabels.For([new AfterburnerGpu("GTX 1080 Ti", "GDDR5X (Micron)")]);

        Assert.Equal(
        [
            new GraphLabel("GPU temperature", "GTX 1080 Ti"),
            new GraphLabel("GPU usage", "GTX 1080 Ti"),
            new GraphLabel("Core clock", "GTX 1080 Ti"),
            new GraphLabel("Power", "GTX 1080 Ti"),
            new GraphLabel("GPU voltage", "GTX 1080 Ti"),
            new GraphLabel("Memory usage", "GDDR5X"),
            new GraphLabel("Memory clock", "GDDR5X"),
        ], labels);
    }

    [Fact]
    public void Several_GPUs_are_numbered_with_every_GPU_line_before_every_memory_line()
    {
        var labels = AfterburnerLabels.For([new AfterburnerGpu("GTX 970", "GDDR5"), new AfterburnerGpu("GTX 970", "GDDR5")]);

        Assert.Equal(
        [
            "GPU1 temperature=GTX 970 1", "GPU1 usage=GTX 970 1", "GPU1 core clock=GTX 970 1", "GPU1 power=GTX 970 1", "GPU1 voltage=GTX 970 1",
            "GPU2 temperature=GTX 970 2", "GPU2 usage=GTX 970 2", "GPU2 core clock=GTX 970 2", "GPU2 power=GTX 970 2", "GPU2 voltage=GTX 970 2",
            "GPU1 memory usage=GDDR5 1", "GPU1 memory clock=GDDR5 1",
            "GPU2 memory usage=GDDR5 2", "GPU2 memory clock=GDDR5 2",
        ], labels.Select(l => $"{l.Source}={l.Group}"));
    }

    [Theory]
    [InlineData("GDDR5", "GDDR5")]
    [InlineData("GDDR5X (Micron)", "GDDR5X")]
    [InlineData("DDR3", "DDR3")]
    [InlineData(" HBM2 (Samsung) ", "HBM2")]
    [InlineData("", "VRAM")]
    public void Memory_type_drops_the_maker(string memoryType, string expected) =>
        Assert.Equal(expected, AfterburnerLabels.MemoryTypeName(memoryType));

    [Theory]
    [InlineData("GPU temperature,Core clock,CPU temperature", 1)]
    [InlineData("GPU1 temperature,GPU2 temperature,GPU1 power,CPU1 temperature", 2)]
    [InlineData("CPU temperature,CPU12 clock,RAM usage,Framerate", 0)]
    [InlineData("GPU1 usage,GPU3 usage,GPU2 usage", 3)]
    public void Afterburners_GPU_count_comes_from_its_graph_names(string sources, int expected) =>
        Assert.Equal(expected, AfterburnerLabels.GpuCount(sources.Split(',')));

    [Fact]
    public void GPU_Zs_discrete_GPUs_are_taken_in_PCI_bus_order()
    {
        GpuZCard[] cards =
        [
            new("NVIDIA GeForce GTX 970", "NVIDIA", "10DE", "GDDR5", 4096, "3:0:0", "PCIe x16 3.0 @ x8 3.0"),
            new("Intel(R) HD Graphics 530", "Intel", "8086", "DDR4", 0, "0:2:0", "N/A"),
            new("NVIDIA GeForce GTX 980", "NVIDIA", "10DE", "GDDR5", 4096, "1:0:0", "PCIe x16 3.0 @ x8 3.0"),
        ];

        Assert.Equal(
            [new AfterburnerGpu("GTX 980", "GDDR5"), new AfterburnerGpu("GTX 970", "GDDR5")],
            AfterburnerGpu.FromGpuZ(cards));
    }

    [Fact]
    public void Gpus_are_described_for_the_console() =>
        Assert.Equal("GTX 690 1 (GDDR5 1), GTX 690 2 (GDDR5 2)",
            AfterburnerService.Describe([new AfterburnerGpu("GTX 690", "GDDR5"), new AfterburnerGpu("GTX 690", "GDDR5")]));
}
