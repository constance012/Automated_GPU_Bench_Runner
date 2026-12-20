using System.Globalization;
using System.Text;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>What the Driver tab needs from one <c>.inf</c> file: its device class, driver date and version, and the cards it lists.</summary>
public sealed record InfInfo(string Path, string Class, DateOnly? Date, Version? Version, IReadOnlySet<string> HardwareIds)
{
    public bool IsDisplay => Class.Equals("Display", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads a driver <c>.inf</c>: <c>Class</c> and <c>DriverVer</c> from its <c>[Version]</c> section
/// (<c>DriverVer = 06/25/2026, 32.0.15.8278</c>) and every PCI ID it lists. The version comes from here, never the
/// file name, which a download may have lost.
/// </summary>
public static class InfFile
{
    private static readonly string[] DateFormats = ["MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy", "M-d-yyyy"];

    public static InfInfo Read(string path) => Parse(path, ReadText(path));

    internal static InfInfo Parse(string path, string text)
    {
        var section = string.Empty;
        var infClass = string.Empty;
        DateOnly? date = null;
        Version? version = null;
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rawLine in text.Split('\n'))
        {
            var line = StripComment(rawLine).Trim();
            if (line.Length == 0)
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }

            if (section.Equals("Version", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') is var eq and > 0)
            {
                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim().Trim('"');
                if (key.Equals("Class", StringComparison.OrdinalIgnoreCase))
                    infClass = value;
                else if (key.Equals("DriverVer", StringComparison.OrdinalIgnoreCase))
                    (date, version) = ParseDriverVer(value);
                continue;
            }

            foreach (var id in HardwareIds.FindAll(line))
                ids.Add(id);
        }

        return new InfInfo(path, infClass, date, version, ids);
    }

    /// <summary><c>06/25/2026, 32.0.15.8278</c> → its date and version; either is null when it can't be read.</summary>
    internal static (DateOnly? Date, Version? Version) ParseDriverVer(string value)
    {
        var parts = value.Split(',', 2, StringSplitOptions.TrimEntries);
        DateOnly? date = DateOnly.TryParseExact(parts[0], DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        Version? version = parts.Length > 1 && Version.TryParse(parts[1], out var v) ? v : null;
        return (date, version);
    }

    private static string StripComment(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
                quoted = !quoted;
            else if (line[i] == ';' && !quoted)
                return line[..i];
        }

        return line;
    }

    /// <summary>INF files come as UTF-16 (with or without a BOM), UTF-8 or the ANSI code page.</summary>
    internal static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 4 && bytes[1] == 0 && bytes[3] == 0)
            return Encoding.Unicode.GetString(bytes);
        return Encoding.Latin1.GetString(bytes);
    }
}
