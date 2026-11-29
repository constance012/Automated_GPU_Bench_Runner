using System.Text.RegularExpressions;

namespace GpuBenchRunner.Core.Afterburner;

/// <summary>Where Afterburner's screen capture hotkey saves, from <c>[Settings]</c> of <c>MSIAfterburner.cfg</c>.</summary>
public sealed record ScreenCaptureSettings(string Folder, string Format);

/// <summary>
/// Finds the screenshot a game run left: Afterburner names each one after the captured program's exe and the time
/// (<c>ROTTR_2026_11_24_21_05_33_123.png</c>) and also captures other programs (<c>SocialClubHelper_…</c>), so only
/// files starting with the game's exe name and saved since the game started count; the last one saved wins.
/// </summary>
public static partial class AfterburnerScreenshots
{
    /// <summary>The capture folder and format (bmp, png, jpg); null when the file has no capture folder.</summary>
    public static ScreenCaptureSettings? ReadSettings(string configText)
    {
        var folder = Setting(configText, "ScreenCaptureFolder");
        if (string.IsNullOrWhiteSpace(folder))
            return null;
        var format = Setting(configText, "ScreenCaptureFormat");
        return new ScreenCaptureSettings(folder.Trim(), string.IsNullOrWhiteSpace(format) ? "bmp" : format.Trim().ToLowerInvariant());
    }

    /// <summary>
    /// The newest file in <paramref name="files"/> (path and last write time) named <c>&lt;processName&gt;_…</c>
    /// and saved at or after <paramref name="since"/>; null when there is none.
    /// </summary>
    public static string? PickLatest(IEnumerable<(string Path, DateTime WrittenUtc)> files, string processName, DateTime sinceUtc) =>
        files
            .Where(f => IsCaptureOf(Path.GetFileName(f.Path), processName) && f.WrittenUtc >= sinceUtc)
            .OrderByDescending(f => f.WrittenUtc)
            .Select(f => f.Path)
            .FirstOrDefault();

    /// <summary>The newest matching image in <paramref name="folder"/>; null when there is none or no such folder.</summary>
    public static string? FindLatest(string folder, string processName, DateTime sinceUtc)
    {
        if (!Directory.Exists(folder))
            return null;
        var files = new DirectoryInfo(folder).EnumerateFiles($"{processName}_*")
            .Where(f => ImageExtensions.Contains(f.Extension))
            .Select(f => (f.FullName, f.LastWriteTimeUtc));
        return PickLatest(files, processName, sinceUtc);
    }

    /// <summary>True for <c>ROTTR_2026_11_24_21_05_33_123.png</c> and <c>ROTTR.exe</c>'s process name <c>ROTTR</c>.</summary>
    public static bool IsCaptureOf(string fileName, string processName) =>
        fileName.StartsWith(processName + "_", StringComparison.OrdinalIgnoreCase)
        && CaptureStamp().IsMatch(Path.GetFileNameWithoutExtension(fileName)[(processName.Length + 1)..])
        && ImageExtensions.Contains(Path.GetExtension(fileName));

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".bmp", ".jpg", ".jpeg", ".tga" };

    private static string? Setting(string text, string key)
    {
        var match = Regex.Match(text, $@"^\s*{Regex.Escape(key)}\s*=(?<value>.*?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return match.Success ? match.Groups["value"].Value : null;
    }

    /// <summary>Afterburner's time stamp: year, month, day, hour, minute, second, milliseconds.</summary>
    [GeneratedRegex(@"^\d{4}_\d{2}_\d{2}_\d{2}_\d{2}_\d{2}(_\d{1,3})?$")]
    private static partial Regex CaptureStamp();
}
