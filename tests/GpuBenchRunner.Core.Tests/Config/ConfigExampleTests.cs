using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Tests.Config;

/// <summary>Guards the committed config/config.example.json against typos in templates and keys.</summary>
public class ConfigExampleTests
{
    private static AppConfig LoadExample() =>
        ConfigLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName));

    [Fact]
    public void Example_config_is_valid()
    {
        var errors = LoadExample().Validate();
        Assert.Empty(errors);
    }

    [Fact]
    public void Example_config_has_the_four_steps_in_order()
    {
        var ids = LoadExample().Steps.Select(s => s.Id).ToArray();
        Assert.Equal(["gpuz", "furmark", "occt", "heaven"], ids);
    }

    [Theory]
    [InlineData("gpuz", "gpu_z_galax_gtx_750_slim_oc.png")]
    [InlineData("furmark", "Galax_GTX_750_Slim_FurMark_10_Mins.png")]
    [InlineData("occt", "Galax_GTX_750_Slim_OCCT_Vram_Test.png")]
    [InlineData("heaven", "Galax_GTX_750_Slim_Stock_Performance.png")]
    public void Example_config_produces_the_spec_file_names(string stepId, string expected)
    {
        var step = LoadExample().GetStep(stepId)!;
        var path = step.BuildOutputPath(new CardInfo("Galax", "GTX 750", "Slim", "OC"));
        Assert.Equal(expected, Path.GetFileName(path));
    }

    [Fact]
    public void Unknown_token_in_config_is_reported()
    {
        var config = ConfigLoader.Parse("""
            { "steps": [ { "id": "x", "exePath": "x.exe", "windowTitle": "X", "localFolder": "C:\\out",
                           "fileNameTemplate": "{brand}_{colour}", "caseStyle": "TitleCase" } ] }
            """);
        Assert.Contains(config.Validate(), e => e.Contains("{colour}"));
    }
}
