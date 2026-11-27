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
    public void Example_inventory_matches_the_sheet_and_sets_no_spreadsheet()
    {
        // The sheet's ID is this PC's setting (config.local.json); the example only holds the layout.
        var inventory = LoadExample().Inventory;

        Assert.Equal("", inventory.SpreadsheetId);
        Assert.Equal("", inventory.ServiceAccountKeyPath);
        Assert.Equal(("MAIN LIST", 2), (inventory.SheetName, inventory.HeaderRow));
        Assert.Equal(
            ["Card ID", "Manufacturer", "Model", "Variant", "Overall Condition", "Cooler Condition", "POST?", "Stress Test?", "VRAM Test?", "Benchmark?", "Cleaned?", "Stable?"],
            inventory.Columns.All().Select(c => c.Name));
        // The Game step ticks no column: Benchmark? stays Heaven's.
        Assert.Equal(["POST?", "Stress Test?", "VRAM Test?", "Benchmark?", null],
            LoadExample().Steps.Select(s => inventory.Columns.ForStep(s.Id)));
    }

    [Fact]
    public void A_local_spreadsheet_ID_is_laid_over_the_example()
    {
        var dir = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            ConfigLoader.SetLocalValue(dir, ["inventory", "spreadsheetId"], "sheet-123");

            var (config, _) = ConfigLoader.Load(Path.Combine(AppContext.BaseDirectory, "config"), dir);

            Assert.Equal("sheet-123", config.Inventory.SpreadsheetId);
            Assert.Equal("MAIN LIST", config.Inventory.SheetName);
            Assert.Equal("Cooler Condition", config.Inventory.Columns.Cooler);
            Assert.Equal(Path.Combine(AppPaths.UserDataDir, "google-service-account.json"), config.Inventory.ResolveKeyPath());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Example_config_has_the_five_steps_in_order()
    {
        var ids = LoadExample().Steps.Select(s => s.Id).ToArray();
        Assert.Equal(["gpuz", "furmark", "occt", "heaven", "game"], ids);
    }

    // The Game step: a folder per game in the master folder, a brand subfolder, the game and the preset last.
    [Theory]
    [InlineData("TR2013", "Medium", @"D:\GpuBench\TR2013 Benchmark\Galax\Galax_GTX_750_Slim_OC_TR2013_Benchmark_Medium.png")]
    [InlineData("RotTR", "High", @"D:\GpuBench\RotTR Benchmark\Galax\Galax_GTX_750_Slim_OC_RotTR_Benchmark_High.png")]
    [InlineData("SotTR", "Highest", @"D:\GpuBench\SotTR Benchmark\Galax\Galax_GTX_750_Slim_OC_SotTR_Benchmark_Highest.png")]
    public void Example_Game_step_produces_the_spec_paths(string game, string preset, string expected)
    {
        var step = LoadExample().GetStep("game")!;
        step.Options["game"] = game;
        step.Options["preset"] = preset;

        Assert.Equal(expected, step.BuildOutputPath(new CardInfo("Galax", "GTX 750", "Slim", "OC")));
    }

    [Fact]
    public void The_Game_step_needs_Steam_a_game_and_a_saved_preset()
    {
        var config = LoadExample();
        var step = config.GetStep("game")!;
        var card = new CardInfo("Galax", "GTX 750", "Slim", "OC");
        IReadOnlyList<string> Problems() => GpuBenchRunner.Core.Jobs.JobValidator.Validate(config, card, ["game"], fileExists: _ => true);

        Assert.Equal(["Game benchmark: choose its executable.", "Game benchmark: save a graphics preset for the game (Save preset), then pick it."], Problems());

        step.ExePath = @"I:\Steam\steam.exe";
        step.Options["game"] = "Minesweeper";
        step.Options["preset"] = "High";
        Assert.Equal(["Game benchmark: choose a game."], Problems());

        step.Options["game"] = "SotTR";
        Assert.Empty(Problems());
    }

    [Fact]
    public void Example_Game_step_is_optional_off_by_default_and_waits_15_minutes()
    {
        var step = LoadExample().GetStep("game")!;

        Assert.True(step.Optional);
        Assert.False(step.Enabled);
        Assert.Equal(900, step.DurationSeconds);
        Assert.Equal("", step.ExePath);
        Assert.Equal("1920x1080", step.GetOption("resolution", ""));
        Assert.All(LoadExample().Steps.Where(s => s.Id != "game"), s => Assert.False(s.Optional));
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
    public void Example_sounds_repeat_every_30_and_10_seconds_for_5_minutes_on_Windows_default()
    {
        var sounds = LoadExample().Sounds;
        Assert.False(sounds.Muted);
        Assert.Equal(100, sounds.Volume);
        Assert.Equal(string.Empty, sounds.OutputDevice);
        Assert.Equal(30, sounds.JobEndRepeatSeconds);
        Assert.Equal(10, sounds.AbortRepeatSeconds);
        Assert.Equal(5, sounds.RepeatMinutes);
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
