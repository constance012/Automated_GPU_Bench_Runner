using GpuBenchRunner.Core.Capture;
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

    // GPU-Z files go in a brand subfolder, the others in a model subfolder; every name keeps the suffix.
    [Theory]
    [InlineData("gpuz", @"D:\GpuBench\GPU-Z\Galax\gpu_z_galax_gtx_750_slim_oc.png")]
    [InlineData("furmark", @"D:\GpuBench\FurMark\GTX 750\Galax_GTX_750_Slim_OC_FurMark_10_Mins.png")]
    [InlineData("occt", @"D:\GpuBench\OCCT\GTX 750\Galax_GTX_750_Slim_OC_OCCT_Vram_Test.png")]
    [InlineData("heaven", @"D:\GpuBench\Heaven\GTX 750\Galax_GTX_750_Slim_OC_Stock_Performance.png")]
    public void Example_config_produces_the_spec_paths(string stepId, string expected)
    {
        var step = LoadExample().GetStep(stepId)!;
        Assert.Equal(expected, step.BuildOutputPath(new CardInfo("Galax", "GTX 750", "Slim", "OC")));
    }

    [Fact]
    public void Example_FurMark_title_matches_any_FurMark_2_version()
    {
        var step = LoadExample().GetStep("furmark")!;
        Assert.True(WindowTitleMatcher.IsMatch("Geeks3D FurMark 2.3.0.0 - [OpenGL]", step.WindowTitle, step.WindowMatch));
        Assert.True(WindowTitleMatcher.IsMatch("Geeks3D FurMark 2.10.12.5 - x", step.WindowTitle, step.WindowMatch));
        Assert.False(WindowTitleMatcher.IsMatch("FurMark 2", step.WindowTitle, step.WindowMatch));
    }

    [Fact]
    public void Example_watchdog_warns_at_85_and_aborts_at_95()
    {
        var watchdog = LoadExample().Watchdog;
        Assert.Equal(85, watchdog.WarnTemperatureC);
        Assert.Equal(95, watchdog.MaxTemperatureC);
    }

    [Fact]
    public void Warning_temperature_at_or_above_the_abort_limit_is_reported()
    {
        var config = LoadExample();
        config.Watchdog.WarnTemperatureC = 95;
        Assert.Contains(config.Validate(), e => e.Contains("warnTemperatureC"));
    }

    [Fact]
    public void Unknown_token_in_subfolder_template_is_reported()
    {
        var config = ConfigLoader.Parse("""
            { "steps": [ { "id": "x", "exePath": "x.exe", "windowTitle": "X", "localFolder": "C:\\out",
                           "subfolderTemplate": "{colour}", "fileNameTemplate": "{brand}" } ] }
            """);
        Assert.Contains(config.Validate(), e => e.Contains("subfolderTemplate") && e.Contains("{colour}"));
    }

    [Fact]
    public void Unknown_token_in_config_is_reported()
    {
        var config = ConfigLoader.Parse("""
            { "steps": [ { "id": "x", "exePath": "x.exe", "windowTitle": "X", "localFolder": "C:\\out",
                           "fileNameTemplate": "{brand}_{colour}", "caseStyle": "AsTyped" } ] }
            """);
        Assert.Contains(config.Validate(), e => e.Contains("{colour}"));
    }
}
