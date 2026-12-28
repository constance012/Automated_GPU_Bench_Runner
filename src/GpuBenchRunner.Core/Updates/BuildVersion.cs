using System.Diagnostics;

namespace GpuBenchRunner.Core.Updates;

/// <summary>
/// A runner build: its version and the commit it was built from. The SDK stamps both into the exe
/// ("1.4.0+b3c08a2…"), so two test builds of the same version can be told apart, however they got here.
/// </summary>
public sealed record BuildVersion(Version Version, string? Commit)
{
    /// <summary>Parses an informational version, "1.4.0+b3c08a2…" or "1.4.0"; null when it is neither.</summary>
    public static BuildVersion? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var parts = text.Trim().Split('+', 2);
        if (!Version.TryParse(parts[0], out var version) || version.Build < 0)
            return null;
        var commit = parts.Length > 1 && parts[1].Length >= 7 && parts[1].All(Uri.IsHexDigit) ? parts[1].ToLowerInvariant() : null;
        return new BuildVersion(new Version(version.Major, version.Minor, version.Build), commit);
    }

    /// <summary>The build an exe says it is; null when there is no such file or it carries no version.</summary>
    public static BuildVersion? OfExe(string path) =>
        File.Exists(path) ? Parse(FileVersionInfo.GetVersionInfo(path).ProductVersion) : null;

    /// <summary>"b3c08a2", or empty for a build without a commit.</summary>
    public string ShortCommit => Commit is { } commit ? commit[..7] : string.Empty;

    /// <summary>"v1.4.0 (b3c08a2)".</summary>
    public override string ToString() => $"v{Version}{(Commit is null ? string.Empty : $" ({ShortCommit})")}";
}
