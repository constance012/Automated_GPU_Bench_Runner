namespace GpuBenchRunner.Core.Heaven;

/// <summary>
/// Unigine Heaven 4.0's settings as the form shows them, and the command line its launcher
/// (<c>data\launcher\js</c>) would pass to <c>Heaven.exe</c> for them.
/// </summary>
/// <remarks>
/// The fixed part (windowed, no anti-aliasing, no stereo 3D or multi-monitor) is in the step's <c>args</c>; this adds
/// the resolution (<c>-video_mode</c>), <c>-video_app</c> and the <c>-extern_define</c> list. DirectX 9 has no
/// tessellation, so it always gets <c>TESSELLATION_DISABLED</c>, as in the launcher.
/// </remarks>
public static class HeavenSettings
{
    public const string ApiKey = "api";
    public const string QualityKey = "quality";
    public const string TessellationKey = "tessellation";
    public const string ResolutionKey = "resolution";

    /// <summary>
    /// The launcher's numbered 16:9 modes (its <c>Resolution</c> list in <c>browser.js</c>); any other size goes as a
    /// custom one, <c>-video_mode -1 -video_width W -video_height H</c>, as the launcher's Custom choice does.
    /// </summary>
    private static readonly string[] VideoModes = ["640x360", "960x540", "1024x576", "1280x720", "1366x768", "1600x900", "1920x1080", "2560x1440"];

    public static IReadOnlyList<string> Apis { get; } = ["DirectX 11", "DirectX 9", "OpenGL"];

    public static IReadOnlyList<string> Qualities { get; } = ["Low", "Medium", "High", "Ultra"];

    public static IReadOnlyList<string> Tessellations { get; } = ["Disabled", "Moderate", "Normal", "Extreme"];

    public const string DefaultApi = "DirectX 11";
    public const string DefaultQuality = "Ultra";
    public const string DefaultTessellation = "Extreme";

    /// <summary>True when the API supports tessellation (the form greys the drop-down out for DirectX 9).</summary>
    public static bool SupportsTessellation(string api) => !api.Equals("DirectX 9", StringComparison.OrdinalIgnoreCase);

    /// <summary>The resolution's arguments: <c>-video_mode 6</c> for 1920x1080, a custom size for 3840x2160.</summary>
    public static string VideoModeArgs(string resolution)
    {
        var (width, height) = Config.Resolutions.Parse(resolution);
        var mode = Array.IndexOf(VideoModes, $"{width}x{height}");
        return mode >= 0 ? $"-video_mode {mode}" : $"-video_mode -1 -video_width {width} -video_height {height}";
    }

    /// <summary>
    /// The arguments for the chosen settings, e.g. <c>-video_mode 6 -video_app direct3d11 -extern_define
    /// ",RELEASE,LANGUAGE_EN,QUALITY_ULTRA,TESSELLATION_EXTREME"</c>. Unknown values throw
    /// <see cref="ArgumentException"/> so a typo in the config is caught before a run.
    /// </summary>
    public static string BuildArgs(string api, string quality, string tessellation, string resolution = Config.Resolutions.Default)
    {
        string videoMode;
        try
        {
            videoMode = VideoModeArgs(resolution);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException($"Heaven resolution: {ex.Message}", ex);
        }

        var videoApp = Pick(api, Apis, "api") switch
        {
            "DirectX 11" => "direct3d11",
            "DirectX 9" => "direct3d9",
            _ => "opengl",
        };
        var qualityDefine = "QUALITY_" + Pick(quality, Qualities, "quality").ToUpperInvariant();
        var tessellationDefine = "TESSELLATION_" + (SupportsTessellation(api)
            ? Pick(tessellation, Tessellations, "tessellation").ToUpperInvariant()
            : "DISABLED");

        return $"{videoMode} -video_app {videoApp} -extern_define \",RELEASE,LANGUAGE_EN,{qualityDefine},{tessellationDefine}\"";
    }

    private static string Pick(string value, IReadOnlyList<string> allowed, string name) =>
        allowed.FirstOrDefault(a => a.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Heaven {name} '{value}' is not one of: {string.Join(", ", allowed)}.");
}
