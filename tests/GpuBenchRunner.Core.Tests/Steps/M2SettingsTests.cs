using System.Text.Json.Nodes;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Heaven;
using GpuBenchRunner.Core.Occt;

namespace GpuBenchRunner.Core.Tests.Steps;

/// <summary>Heaven's command-line options and the OCCT config the runner writes before launch.</summary>
public sealed class M2SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Theory]
    [InlineData("DirectX 11", "Ultra", "Extreme", "-video_mode 6 -video_app direct3d11 -extern_define \",RELEASE,LANGUAGE_EN,QUALITY_ULTRA,TESSELLATION_EXTREME\"")]
    [InlineData("OpenGL", "low", "moderate", "-video_mode 6 -video_app opengl -extern_define \",RELEASE,LANGUAGE_EN,QUALITY_LOW,TESSELLATION_MODERATE\"")]
    [InlineData("DirectX 9", "High", "Extreme", "-video_mode 6 -video_app direct3d9 -extern_define \",RELEASE,LANGUAGE_EN,QUALITY_HIGH,TESSELLATION_DISABLED\"")]
    public void Heaven_settings_become_launcher_arguments(string api, string quality, string tessellation, string expected)
    {
        Assert.Equal(expected, HeavenSettings.BuildArgs(api, quality, tessellation));
    }

    // The launcher's numbered 16:9 modes; other sizes go as a custom one.
    [Theory]
    [InlineData("640x360", "-video_mode 0")]
    [InlineData("960x540", "-video_mode 1")]
    [InlineData("1024x576", "-video_mode 2")]
    [InlineData("1280x720", "-video_mode 3")]
    [InlineData("1366x768", "-video_mode 4")]
    [InlineData("1600x900", "-video_mode 5")]
    [InlineData("1920x1080", "-video_mode 6")]
    [InlineData("2560x1440", "-video_mode 7")]
    [InlineData("3840x2160", "-video_mode -1 -video_width 3840 -video_height 2160")]
    public void Heaven_resolutions_become_its_video_mode(string resolution, string expected)
    {
        Assert.Equal(expected, HeavenSettings.VideoModeArgs(resolution));
        Assert.StartsWith(expected + " -video_app", HeavenSettings.BuildArgs("DirectX 11", "Ultra", "Extreme", resolution));
    }

    [Fact]
    public void Every_offered_resolution_works_for_Heaven() =>
        Assert.All(Resolutions.All, r => HeavenSettings.VideoModeArgs(r));

    [Fact]
    public void Unknown_Heaven_setting_is_rejected()
    {
        var ex = Assert.Throws<ArgumentException>(() => HeavenSettings.BuildArgs("Vulkan", "Ultra", "Extreme"));
        Assert.Contains("DirectX 11", ex.Message);
        Assert.Throws<ArgumentException>(() => HeavenSettings.BuildArgs("DirectX 11", "Ultra", "Extreme", "big"));
    }

    [Fact]
    public void Step_options_fall_back_when_missing_and_ignore_key_case()
    {
        var step = new StepConfig { Options = new(StringComparer.OrdinalIgnoreCase) { ["Quality"] = " High " } };

        Assert.Equal("High", step.GetOption("quality", "Ultra"));
        Assert.Equal("DirectX 11", step.GetOption("api", "DirectX 11"));
    }

    [Fact]
    public void Example_config_has_Heaven_and_OCCT_defaults()
    {
        var config = ConfigLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName));

        var heaven = config.GetStep("heaven")!;
        Assert.Equal("DirectX 11", heaven.GetOption(HeavenSettings.ApiKey, "?"));
        Assert.Equal("Ultra", heaven.GetOption(HeavenSettings.QualityKey, "?"));
        Assert.Equal("Extreme", heaven.GetOption(HeavenSettings.TessellationKey, "?"));
        Assert.Equal("1920x1080", heaven.GetOption(HeavenSettings.ResolutionKey, "?"));
        Assert.DoesNotContain("-video_mode", heaven.Args); // added from the resolution option

        var occt = config.GetStep("occt")!;
        Assert.Equal("100", occt.GetOption("memoryPercent", "?"));
        Assert.Equal(600, occt.DurationSeconds);
    }

    [Fact]
    public void OCCT_config_is_set_to_the_VRAM_test_and_keeps_everything_else()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, OcctConfigFile.FileName);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Occt", OcctConfigFile.FileName), path);

        Assert.True(OcctConfigFile.PrepareVramTest(path, TimeSpan.FromMinutes(10), 100));

        var root = JsonNode.Parse(File.ReadAllText(path))!;
        var period = root["StabilitySchedule"]!["Periods"]![0]!;
        Assert.Equal("Vram", (string)period["TestType"]!);
        Assert.Equal("00:10:00", (string)period["Duration"]!);
        Assert.False((bool)period["IsInfinite"]!);
        Assert.Equal(100, (int)period["VramConfig"]!["MemoryInPercent"]!);
        Assert.Equal("Percent", (string)period["VramConfig"]!["MemoryMemUnit"]!);
        Assert.Equal(1525, (int)root["WindowWidth"]!);
        Assert.Equal(900, (int)root["WindowHeight"]!);
        Assert.Equal(0, (int)root["WindowState"]!);
        // Untouched: other settings, the benchmark schedule, and readable sensor names.
        Assert.Equal("English", (string)root["Language"]!);
        Assert.Equal("CpuBenchmark", (string)root["BenchmarkSchedule"]!["Periods"]![0]!["TestType"]!);
        Assert.Contains("\"+5V\"", File.ReadAllText(path));
    }

    [Fact]
    public void OCCT_memory_percent_is_clamped_and_short_durations_work()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, OcctConfigFile.FileName);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Occt", OcctConfigFile.FileName), path);

        OcctConfigFile.PrepareVramTest(path, TimeSpan.FromSeconds(90), 250);

        var period = JsonNode.Parse(File.ReadAllText(path))!["StabilitySchedule"]!["Periods"]![0]!;
        Assert.Equal("00:01:30", (string)period["Duration"]!);
        Assert.Equal(100, (int)period["VramConfig"]!["MemoryInPercent"]!);
    }

    [Fact]
    public void Missing_OCCT_config_is_left_alone()
    {
        Assert.False(OcctConfigFile.PrepareVramTest(Path.Combine(_dir, OcctConfigFile.FileName), TimeSpan.FromMinutes(10), 100));
        Assert.False(Directory.Exists(_dir));
    }
}
