using GpuBenchRunner.Core.GpuZ;

namespace GpuBenchRunner.Core.Afterburner;

/// <summary>One GPU as GPU-Z found it, for Afterburner's OSD: "GTX 690" and "GDDR5".</summary>
public sealed record AfterburnerGpu(string Model, string MemoryType)
{
    /// <summary>
    /// GPU-Z's discrete GPUs in PCI bus order (the dump's <c>location</c>, "bus:device:function"), which is taken as
    /// Afterburner's GPU1, GPU2 order. On the bench both are the same model (SLI or a dual-GPU card) anyway.
    /// </summary>
    public static IReadOnlyList<AfterburnerGpu> FromGpuZ(IReadOnlyList<GpuZCard> cards) =>
        cards.Where(c => !c.IsIntegrated)
            .Select((card, index) => (card, index))
            .OrderBy(x => LocationKey(x.card.Location))
            .ThenBy(x => x.index)
            .Select(x => new AfterburnerGpu(GpuZDump.SuggestModel(x.card.Name), x.card.MemoryType))
            .ToList();

    /// <summary>
    /// The same GPUs named <paramref name="model"/> (the Relabel button: the form's model, e.g. from the sheet, when GPU-Z
    /// only knows a series such as "HD 6800 Series"). Every GPU gets it, since an SLI pair or a dual-GPU card is one
    /// model; the memory types stay GPU-Z's.
    /// </summary>
    public static IReadOnlyList<AfterburnerGpu> WithModel(IReadOnlyList<AfterburnerGpu> gpus, string model) =>
        gpus.Select(gpu => gpu with { Model = model.Trim() }).ToList();

    /// <summary>"1:0:0" → 1_000_000; unreadable locations sort last, in GPU-Z's order.</summary>
    private static long LocationKey(string location)
    {
        var parts = location.Split(':');
        if (parts.Length != 3)
            return long.MaxValue;
        long key = 0;
        foreach (var part in parts)
        {
            if (!int.TryParse(part.Trim(), out var n) || n is < 0 or > 999)
                return long.MaxValue;
            key = key * 1000 + n;
        }

        return key;
    }
}

/// <summary>One graph to label: its name in Afterburner (<c>GPU1 core clock</c>) and its group name.</summary>
public sealed record GraphLabel(string Source, string Group);

/// <summary>
/// The group names and order Afterburner's GPU graphs get for the GPUs in the machine. With one GPU the graphs are
/// named "GPU temperature", "Memory usage" and so on; with several, "GPU1 temperature", "GPU2 memory usage" (checked
/// on Afterburner 4.6.6 with a GTX 1080 Ti and a GTX 690). Each GPU's line is temperature, usage, core clock, power
/// and voltage, grouped under its model; its memory line is memory usage and memory clock, under its memory type.
/// Every GPU line comes before every memory line; with several GPUs each group gets the GPU's number
/// ("GTX 970 1", "GDDR5 2").
/// </summary>
public static class AfterburnerLabels
{
    private static readonly string[] CoreGraphs = ["temperature", "usage", "core clock", "power", "voltage"];
    private static readonly string[] MemoryGraphs = ["memory usage", "memory clock"];

    /// <summary>The single-GPU names, which don't simply drop the number ("Core clock", not "GPU core clock").</summary>
    private static readonly Dictionary<string, string> SingleGpuNames = new()
    {
        ["temperature"] = "GPU temperature",
        ["usage"] = "GPU usage",
        ["core clock"] = "Core clock",
        ["power"] = "Power",
        ["voltage"] = "GPU voltage",
        ["memory usage"] = "Memory usage",
        ["memory clock"] = "Memory clock",
    };

    /// <summary>Every graph to label, in the order they go at the top of the list.</summary>
    public static IReadOnlyList<GraphLabel> For(IReadOnlyList<AfterburnerGpu> gpus)
    {
        var labels = new List<GraphLabel>();
        AddLine(gpu => gpu.Model, CoreGraphs);
        AddLine(gpu => MemoryTypeName(gpu.MemoryType), MemoryGraphs);
        return labels;

        void AddLine(Func<AfterburnerGpu, string> group, string[] graphs)
        {
            for (var i = 0; i < gpus.Count; i++)
            {
                var name = group(gpus[i]);
                if (gpus.Count > 1)
                    name = $"{name} {i + 1}";
                foreach (var graph in graphs)
                    labels.Add(new GraphLabel(SourceName(graph, gpus.Count > 1 ? i + 1 : null), name));
            }
        }
    }

    /// <summary>Afterburner's name for a graph of GPU <paramref name="number"/> (null when there is only one GPU).</summary>
    public static string SourceName(string graph, int? number) =>
        number is { } n ? $"GPU{n} {graph}" : SingleGpuNames[graph];

    /// <summary>
    /// Which of our graphs a name is, whatever the GPU count it is named for: "GPU2 core clock" and "Core clock" are
    /// both "core clock". Null for any other graph.
    /// </summary>
    public static string? GraphOf(string source)
    {
        foreach (var (graph, single) in SingleGpuNames)
        {
            if (source == single)
                return graph;
        }

        if (source.Length > 3 && source.StartsWith("GPU", StringComparison.Ordinal) && char.IsAsciiDigit(source[3]))
        {
            var end = 3;
            while (end < source.Length && char.IsAsciiDigit(source[end]))
                end++;
            if (end < source.Length && source[end] == ' ' && SingleGpuNames.ContainsKey(source[(end + 1)..]))
                return source[(end + 1)..];
        }

        return null;
    }

    /// <summary>GPU-Z's memory type without the maker: "GDDR5X (Micron)" → "GDDR5X".</summary>
    public static string MemoryTypeName(string memoryType)
    {
        var bracket = memoryType.IndexOf('(');
        var name = (bracket >= 0 ? memoryType[..bracket] : memoryType).Trim();
        return name.Length > 0 ? name : "VRAM";
    }

    /// <summary>
    /// How many GPUs Afterburner lists: the highest N of its "GPUN ..." graphs, 1 when it only has the single-GPU
    /// names, 0 when it has no GPU graphs at all.
    /// </summary>
    public static int GpuCount(IEnumerable<string> sources)
    {
        var count = 0;
        foreach (var source in sources)
        {
            if (source.Length > 3 && source.StartsWith("GPU", StringComparison.Ordinal) && char.IsAsciiDigit(source[3]))
            {
                var end = 3;
                while (end < source.Length && char.IsAsciiDigit(source[end]))
                    end++;
                if (end < source.Length && source[end] == ' ' && int.TryParse(source[3..end], out var n))
                    count = Math.Max(count, n);
            }
            else if (count == 0 && SingleGpuNames.ContainsValue(source))
            {
                count = 1;
            }
        }

        return count;
    }
}
