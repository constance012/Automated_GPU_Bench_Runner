namespace GpuBenchRunner.Core.Heaven;

/// <summary>
/// Unigine Heaven 4.0's settings as the form shows them, and the command line its launcher
/// (<c>data\launcher\js</c>) would pass to <c>Heaven.exe</c> for them.
/// </summary>
/// <remarks>
/// The fixed part (resolution, windowed, no anti-aliasing, no stereo 3D or multi-monitor) is in the step's
/// <c>args</c>; this adds <c>-video_app</c> and the <c>-extern_define</c> list. DirectX 9 has no tessellation, so it
/// always gets <c>TESSELLATION_DISABLED</c>, as in the launcher.
/// </remarks>
public static class HeavenSettings
{
    public const string ApiKey = "api";
    public const string QualityKey = "quality";
    public const string TessellationKey = "tessellation";

    public static IReadOnlyList<string> Apis { get; } = ["DirectX 11", "DirectX 9", "OpenGL"];

    public static IReadOnlyList<string> Qualities { get; } = ["Low", "Medium", "High", "Ultra"];

    public static IReadOnlyList<string> Tessellations { get; } = ["Disabled", "Moderate", "Normal", "Extreme"];

    public const string DefaultApi = "DirectX 11";
    public const string DefaultQuality = "Ultra";
    public const string DefaultTessellation = "Extreme";

    /// <summary>True when the API supports tessellation (the form greys the drop-down out for DirectX 9).</summary>
    public static bool SupportsTessellation(string api) => !api.Equals("DirectX 9", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The arguments for the chosen settings, e.g.
    /// <c>-video_app direct3d11 -extern_define ",RELEASE,LANGUAGE_EN,QUALITY_ULTRA,TESSELLATION_EXTREME"</c>.
    /// Unknown values throw <see cref="ArgumentException"/> so a typo in the config is caught before a run.
    /// </summary>
    public static string BuildArgs(string api, string quality, string tessellation)
    {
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

        return $"-video_app {videoApp} -extern_define \",RELEASE,LANGUAGE_EN,{qualityDefine},{tessellationDefine}\"";
    }

    private static string Pick(string value, IReadOnlyList<string> allowed, string name) =>
        allowed.FirstOrDefault(a => a.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Heaven {name} '{value}' is not one of: {string.Join(", ", allowed)}.");
}
