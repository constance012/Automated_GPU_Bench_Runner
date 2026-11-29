namespace GpuBenchRunner.Core.Config;

/// <summary>
/// The 16:9 resolutions Heaven and the Game step offer, smallest first, with 1920x1080 by default. The small ones
/// (down to 640x360) are for legacy cards that don't run well at 1080p.
/// </summary>
public static class Resolutions
{
    public const string Default = "1920x1080";

    public static IReadOnlyList<string> All { get; } =
        ["640x360", "960x540", "1024x576", "1280x720", "1366x768", "1600x900", "1920x1080", "2560x1440", "3840x2160"];

    /// <summary>"1920x1080" → (1920, 1080), ignoring case and spaces; throws on anything else.</summary>
    public static (int Width, int Height) Parse(string text)
    {
        var parts = (text ?? string.Empty).Trim().ToLowerInvariant().Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) && w > 0 && h > 0)
            return (w, h);
        throw new FormatException($"'{text}' is not a resolution such as {Default}.");
    }

    /// <summary>The entry of <see cref="All"/> matching <paramref name="text"/>, else <see cref="Default"/> (for a drop-down).</summary>
    public static int IndexOf(string? text)
    {
        var index = All.ToList().FindIndex(r => r.Equals(text?.Trim(), StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : All.ToList().IndexOf(Default);
    }
}
