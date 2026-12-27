using System.Globalization;
using System.Text;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>What the Driver tab needs from one <c>.inf</c> file: its device class, driver date and version, and the cards it lists.</summary>
public sealed record InfInfo(string Path, string Class, DateOnly? Date, Version? Version, IReadOnlySet<string> HardwareIds)
{
    public bool IsDisplay => Class.Equals("Display", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when it lists cards by device alone, whoever made the board. NVIDIA's packages hold one such display .inf
    /// (<c>nv_dispi.inf</c>) and dozens that only list certain makers' boards (<c>&amp;SUBSYS_…</c>).
    /// </summary>
    public bool ForAnyBoard { get; init; }
}

/// <summary>
/// Reads a driver <c>.inf</c>: <c>Class</c> and <c>DriverVer</c> from its <c>[Version]</c> section
/// (<c>DriverVer = 06/25/2026, 32.0.15.8278</c>) and the PCI IDs its models sections point at an install section that
/// installs something: the cards it installs for.
/// The version comes from here, never the file name, which a download may have lost.
/// </summary>
public static class InfFile
{
    private static readonly string[] DateFormats = ["MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy", "M-d-yyyy"];

    public static InfInfo Read(string path) => Parse(path, ReadText(path));

    /// <summary>The directives that make an install section install something: files, registry values, another section.</summary>
    private static readonly string[] InstallingDirectives = ["CopyFiles", "AddReg", "Include", "Needs", "CopyINF", "AddProperty"];

    internal static InfInfo Parse(string path, string text)
    {
        var section = string.Empty;
        var infClass = string.Empty;
        DateOnly? date = null;
        Version? version = null;
        var sectionIds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var models = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasManufacturer = false;
        var modelLines = new List<(string Section, string Install, string[] Ids, bool AnyBoard)>();
        var sectionKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var namedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // sections with an AddService that names a service

        foreach (var rawLine in text.Split('\n'))
        {
            var line = StripComment(rawLine).Trim();
            if (line.Length == 0)
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                if (!sectionKeys.ContainsKey(section))
                    sectionKeys[section] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                continue;
            }

            var eq = line.IndexOf('=');
            if (section.Equals("Version", StringComparison.OrdinalIgnoreCase) && eq > 0)
            {
                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim().Trim('"');
                if (key.Equals("Class", StringComparison.OrdinalIgnoreCase))
                    infClass = value;
                else if (key.Equals("DriverVer", StringComparison.OrdinalIgnoreCase))
                    (date, version) = ParseDriverVer(value);
                continue;
            }

            if (section.Equals("Manufacturer", StringComparison.OrdinalIgnoreCase) && eq > 0)
            {
                // %ATI% = ATI.Mfg, NTamd64.10.0...16299, NTamd64.6.2 → [ATI.Mfg], [ATI.Mfg.NTamd64.10.0...16299], [ATI.Mfg.NTamd64.6.2]
                hasManufacturer = true;
                var parts = line[(eq + 1)..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0)
                {
                    models.Add(parts[0]);
                    foreach (var decoration in parts.Skip(1))
                        models.Add($"{parts[0]}.{decoration}");
                }

                continue;
            }

            if (eq > 0 && sectionKeys.TryGetValue(section, out var keys))
            {
                var key = line[..eq].Trim();
                keys.Add(key);
                // AddService = nvlddmkm, 0x2, … names a service; AddService = ,0x2 is a null driver.
                if (key.Equals("AddService", StringComparison.OrdinalIgnoreCase) && line[(eq + 1)..].Split(',')[0].Trim().Length > 0)
                    namedServices.Add(section);
            }

            var ids = HardwareIds.FindAll(line).ToArray();
            if (!sectionIds.TryGetValue(section, out var set))
                sectionIds[section] = set = new HashSet<string>(StringComparer.Ordinal);
            set.UnionWith(ids);
            if (ids.Length > 0 && eq > 0)
                modelLines.Add((section, line[(eq + 1)..].Split(',')[0].Trim(), ids, !line.Contains("&SUBSYS_", StringComparison.OrdinalIgnoreCase)));
        }

        // The cards a driver installs for are the ones its models sections list. Other sections can name cards too, and
        // a models line can point a card at an install section that installs nothing: AMD's 22.6.1 lists 250 HD 2000 to
        // HD 6000 cards under ati2mtag_Legacy, a null driver (no files, AddService = ,0x2) that only claims cards it no
        // longer supports. Neither counts. An .inf without [Manufacturer] falls back to every section but [ControlFlags]
        // and [Strings].
        var installing = modelLines.Where(l => models.Contains(l.Section) && Installs(l.Install)).ToList();
        var cards = hasManufacturer
            ? installing.SelectMany(l => l.Ids)
            : sectionIds.Where(s => !s.Key.Equals("ControlFlags", StringComparison.OrdinalIgnoreCase) && !s.Key.Equals("Strings", StringComparison.OrdinalIgnoreCase))
                .SelectMany(s => s.Value);
        return new InfInfo(path, infClass, date, version, cards.ToHashSet(StringComparer.Ordinal))
        {
            ForAnyBoard = installing.Any(l => l.AnyBoard),
        };

        // An install section, or its decorated form ([x.NTamd64]), that copies files, adds registry values, pulls in
        // another section or starts a named service. One the .inf doesn't define is given the benefit of the doubt.
        bool Installs(string install)
        {
            var candidates = sectionKeys.Keys.Where(k => k.Equals(install, StringComparison.OrdinalIgnoreCase) ||
                                                         k.StartsWith(install + ".NT", StringComparison.OrdinalIgnoreCase)).ToList();
            if (candidates.Count == 0)
                return true;
            return candidates.Any(c =>
                sectionKeys[c].Any(k => InstallingDirectives.Contains(k, StringComparer.OrdinalIgnoreCase)) ||
                namedServices.Contains(c + ".Services"));
        }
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
