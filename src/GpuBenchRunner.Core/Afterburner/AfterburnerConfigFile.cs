using System.Text;

namespace GpuBenchRunner.Core.Afterburner;

/// <summary>What labelling Afterburner's graphs would change, or why it can't.</summary>
public sealed record AfterburnerPlan(
    string? NewText,
    IReadOnlyList<GraphLabel> Changed,
    IReadOnlyList<string> Missing,
    int AfterburnerGpuCount,
    string? Problem)
{
    /// <summary>True when the file already has these group names and order: nothing to write, no restart.</summary>
    public bool UpToDate => Problem is null && NewText is null;
}

/// <summary>
/// Afterburner's <c>Profiles\MSIAfterburner.cfg</c>, an INI file. <c>[Settings] Sources=</c> lists every graph in the
/// order of the properties list, each with <c>+</c> or <c>-</c>; each graph's <c>[Source &lt;name&gt;]</c> section
/// holds its <c>Group=</c> (empty = "Override group name" unticked). Afterburner keeps sections of GPUs no longer
/// installed, so only graphs that <c>Sources=</c> lists are touched. Every other line stays byte for byte.
/// </summary>
public sealed class AfterburnerConfigFile
{
    public const string FileName = "MSIAfterburner.cfg";

    /// <summary>Afterburner writes the file in the system's ANSI code page; Latin-1 keeps every byte as it was.</summary>
    public static readonly Encoding FileEncoding = Encoding.Latin1;

    private readonly List<string> _lines;
    private readonly string _newLine;
    private readonly bool _endsWithNewLine;

    private AfterburnerConfigFile(List<string> lines, string newLine, bool endsWithNewLine)
    {
        _lines = lines;
        _newLine = newLine;
        _endsWithNewLine = endsWithNewLine;
    }

    public static AfterburnerConfigFile Parse(string text)
    {
        var newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var endsWithNewLine = text.EndsWith('\n');
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (endsWithNewLine)
            lines.RemoveAt(lines.Count - 1);
        return new AfterburnerConfigFile(lines, newLine, endsWithNewLine);
    }

    public static AfterburnerConfigFile Load(string path) => Parse(File.ReadAllText(path, FileEncoding));

    /// <summary>The graphs in <c>Sources=</c>, in order, without their <c>+</c>/<c>-</c>.</summary>
    public IReadOnlyList<string> Sources => SourceEntries().Select(e => e[1..]).ToList();

    /// <summary>A graph's group name, or null when the file has no section for it.</summary>
    public string? GroupOf(string source)
    {
        var line = GroupLine(source);
        return line is null ? null : _lines[line.Value][(GroupKey.Length)..];
    }

    /// <summary>
    /// The file with <paramref name="labels"/> applied: their group names set, and those graphs moved, in this order,
    /// to the top of <c>Sources=</c> (keeping each one's <c>+</c>/<c>-</c>). A graph Afterburner doesn't list (a GT 730
    /// has no power reading) or has no section for (never shown in the OSD) is skipped and reported.
    /// </summary>
    public AfterburnerPlan Plan(IReadOnlyList<GraphLabel> labels, int gpuCount)
    {
        var entries = SourceEntries();
        var afterburnerGpus = AfterburnerLabels.GpuCount(entries.Select(e => e[1..]));
        if (SourcesLine() is null)
            return new AfterburnerPlan(null, [], [], 0, $"the file has no Sources= line in [{SettingsSection}]");
        if (afterburnerGpus != gpuCount)
            return new AfterburnerPlan(null, [], [], afterburnerGpus,
                $"Afterburner lists {Gpus(afterburnerGpus)} and GPU-Z found {Gpus(gpuCount)}");

        var copy = new AfterburnerConfigFile([.. _lines], _newLine, _endsWithNewLine);
        var listed = entries.GroupBy(e => e[1..], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var changed = new List<GraphLabel>();
        var missing = new List<string>();
        var top = new List<string>();
        foreach (var label in labels)
        {
            if (!listed.TryGetValue(label.Source, out var entry))
            {
                missing.Add(label.Source);
                continue;
            }

            top.Add(entry);
            var line = copy.GroupLine(label.Source);
            if (line is null)
            {
                missing.Add(label.Source);
                continue;
            }

            if (copy._lines[line.Value] != GroupKey + label.Group)
            {
                copy._lines[line.Value] = GroupKey + label.Group;
                changed.Add(label);
            }
        }

        var reordered = top.Concat(entries.Where(e => !top.Contains(e))).ToList();
        var orderChanged = !reordered.SequenceEqual(entries);
        if (orderChanged)
            copy._lines[copy.SourcesLine()!.Value] = SourcesKey + string.Join(',', reordered);

        var newText = changed.Count > 0 || orderChanged ? copy.ToText() : null;
        return new AfterburnerPlan(newText, changed, missing, afterburnerGpus, null);

        static string Gpus(int n) => n == 1 ? "1 GPU" : $"{n} GPUs";
    }

    public string ToText() =>
        string.Join(_newLine, _lines) + (_endsWithNewLine ? _newLine : string.Empty);

    private const string SettingsSection = "Settings";
    private const string SourcesKey = "Sources=";
    private const string GroupKey = "Group=";

    private List<string> SourceEntries()
    {
        var line = SourcesLine();
        if (line is null)
            return [];
        return _lines[line.Value][SourcesKey.Length..]
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Where(e => e.Length > 1 && e[0] is '+' or '-')
            .ToList();
    }

    private int? SourcesLine() => KeyLine(SettingsSection, SourcesKey);

    private int? GroupLine(string source) => KeyLine("Source " + source, GroupKey);

    /// <summary>The line of <paramref name="key"/> in section <paramref name="section"/>, or null.</summary>
    private int? KeyLine(string section, string key)
    {
        var header = "[" + section + "]";
        var inSection = false;
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            if (line.StartsWith('['))
            {
                if (inSection)
                    return null;
                inSection = line.Trim() == header;
            }
            else if (inSection && line.StartsWith(key, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return null;
    }
}
