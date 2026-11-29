using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Steam;

namespace GpuBenchRunner.Core.Tests.Steam;

public sealed class GamePresetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_preset_keeps_the_quality_settings_and_drops_the_display_ones()
    {
        // Names from the games' keys on the bench PC (Rise and Shadow share most; Tomb Raider 2013 has its own).
        GraphicsValue[] settings =
        [
            Dword("TextureQuality", 3), Dword("ShadowQuality", 2), Dword("EnableDX12", 1), Dword("DLSS", 0), Dword("Fullscreen", 1),
            Dword("ExclusiveFullscreen", 0), Dword("FullscreenWidth", 2560), Dword("FullscreenHeight", 1440), Dword("RefreshRate", 60),
            Dword("FullscreenRefreshRate", 165), Dword("Monitor", 0), Dword("WindowWidth", 1920), Dword("WindowLeft", 320),
            Dword("UserWindowHeight", 1080), Dword("WindowMaximized", 0), Dword("AdapterId", 0), Dword("DX11AdapterId", 0),
            Dword("DX11OutputId", 0), new("WindowPlacement", GraphicsValue.Binary, "AAEC"), new("Brightness", GraphicsValue.Binary, "AACAPw=="),
        ];

        var preset = GamePreset.FromSettings(" High ", settings);

        Assert.Equal("High", preset.Name);
        Assert.Equal(["TextureQuality", "ShadowQuality", "EnableDX12", "DLSS", "Fullscreen", "ExclusiveFullscreen", "Brightness"],
            preset.Values.Select(v => v.Name));
    }

    [Theory]
    [InlineData("1920x1080", 1920, 1080)]
    [InlineData(" 2560X1440 ", 2560, 1440)]
    public void Resolutions_become_the_fullscreen_size(string text, int width, int height)
    {
        Assert.Equal([Dword("FullscreenWidth", width), Dword("FullscreenHeight", height)], GameResolutions.Values(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1920")]
    [InlineData("0x1080")]
    [InlineData("wide")]
    public void Anything_else_is_not_a_resolution(string text) =>
        Assert.Throws<FormatException>(() => Resolutions.Parse(text));

    [Fact]
    public void The_resolution_list_is_16_by_9_from_640x360_with_1920x1080_as_its_default()
    {
        Assert.Equal(["640x360", "960x540", "1024x576", "1280x720", "1366x768", "1600x900", "1920x1080", "2560x1440", "3840x2160"], Resolutions.All);
        Assert.Equal("1920x1080", Resolutions.Default);
        Assert.All(Resolutions.All, r =>
        {
            var (w, h) = Resolutions.Parse(r);
            Assert.InRange(w / (double)h, 16 / 9.0 - 0.01, 16 / 9.0 + 0.01); // 1366x768 is 16:9 give or take

        });
        Assert.Equal(Resolutions.All.ToList().IndexOf("1920x1080"), Resolutions.IndexOf("800x600"));
        Assert.Equal(1, Resolutions.IndexOf(" 960X540 "));
    }

    [Fact]
    public void Presets_are_saved_per_game_replaced_by_name_and_read_back()
    {
        var store = new GamePresetStore();
        store.Save("RotTR", new GamePreset("High", [Dword("TextureQuality", 2)]));
        store.Save("RotTR", new GamePreset("Very High", [Dword("TextureQuality", 3)]));
        store.Save("SotTR", new GamePreset("High", [Dword("TextureQuality", 2), new("Brightness", GraphicsValue.Binary, "AACAPw==")]));
        store.Save("rottr", new GamePreset("high", [Dword("TextureQuality", 4)]));
        store.SaveTo(_root);

        var loaded = GamePresetStore.Load(_root);

        Assert.Equal(["high", "Very High"], loaded.For("RotTR").Select(p => p.Name));
        Assert.Equal("4", loaded.Find("ROTTR", "HIGH")!.Values[0].Data);
        Assert.Equal(GraphicsValue.Binary, loaded.Find("SotTR", "High")!.Values[1].Kind);
        Assert.Empty(loaded.For("TR2013"));
        Assert.True(loaded.Remove("RotTR", "Very High"));
        Assert.Single(loaded.For("RotTR"));
    }

    [Fact]
    public void No_preset_file_is_an_empty_store() =>
        Assert.Empty(GamePresetStore.Load(_root).Games);

    private static GraphicsValue Dword(string name, int value) => GraphicsValue.FromDWord(name, value);
}
