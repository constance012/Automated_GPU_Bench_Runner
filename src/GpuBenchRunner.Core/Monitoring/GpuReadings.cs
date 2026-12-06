namespace GpuBenchRunner.Core.Monitoring;

public enum GpuVendor
{
    Nvidia,
    Amd,
    Intel,
}

/// <summary>A GPU the temperature source can see, before reading it.</summary>
public sealed record GpuInfo(string Name, GpuVendor Vendor);

/// <summary>
/// One GPU's core temperature, and its load and fan when the card reports them (null when not). <see cref="Label"/>
/// tells GPUs with the same name apart: "NVIDIA GeForce GTX 690 #2" for the second GPU of a dual-GPU card or SLI pair;
/// just the name otherwise.
/// </summary>
public sealed record GpuReading(string Name, float Celsius, string Label, float? LoadPercent = null, float? FanRpm = null, float? FanPercent = null)
{
    /// <summary>"Usage 34 % · Fan 1450 RPM (35 %)"; "—" for what the card doesn't report.</summary>
    public string UsageAndFan
    {
        get
        {
            var usage = LoadPercent is { } load ? $"{load:0} %" : "—";
            var fan = (FanRpm, FanPercent) switch
            {
                ({ } rpm, { } percent) => $"{rpm:0} RPM ({percent:0} %)",
                ({ } rpm, null) => $"{rpm:0} RPM",
                (null, { } percent) => $"{percent:0} %",
                _ => "—",
            };
            return $"Usage {usage} · Fan {fan}";
        }
    }
}

/// <summary>What the sensor source read for one GPU before labelling.</summary>
public sealed record GpuSensors(string Name, float? Celsius, float? LoadPercent = null, float? FanRpm = null, float? FanPercent = null);

/// <summary>
/// Which GPUs the watchdog watches, and which reading counts. Several GPUs (an SLI pair, a dual-GPU card like the
/// GTX 690, or a second card) are all watched and the hottest one counts: an average would hide one die running hot.
/// </summary>
public static class GpuReadings
{
    /// <summary>
    /// The GPUs to watch: every GPU except integrated ones. <paramref name="integratedNames"/> are the integrated GPUs
    /// GPU-Z reported (its dump knows the memory type); without them, Intel GPUs are skipped when an NVIDIA or AMD GPU
    /// is present. If that leaves nothing, every GPU is watched.
    /// </summary>
    public static IReadOnlyList<GpuInfo> Watched(IReadOnlyList<GpuInfo> gpus, IReadOnlyCollection<string>? integratedNames)
    {
        var watched = integratedNames is { Count: > 0 }
            ? gpus.Where(g => !integratedNames.Any(n => n.Trim().Equals(g.Name.Trim(), StringComparison.OrdinalIgnoreCase))).ToList()
            : gpus.Any(g => g.Vendor is GpuVendor.Nvidia or GpuVendor.Amd)
                ? gpus.Where(g => g.Vendor is GpuVendor.Nvidia or GpuVendor.Amd).ToList()
                : gpus.ToList();
        return watched.Count > 0 ? watched : gpus;
    }

    /// <summary>
    /// Readings with labels: a GPU whose name appears more than once gets " #1", " #2"… in the order given.
    /// Entries without a temperature are dropped.
    /// </summary>
    public static IReadOnlyList<GpuReading> Label(IReadOnlyList<(string Name, float? Celsius)> temperatures) =>
        Label(temperatures.Select(t => new GpuSensors(t.Name, t.Celsius)).ToList());

    /// <summary>The same with each GPU's load and fan carried along.</summary>
    public static IReadOnlyList<GpuReading> Label(IReadOnlyList<GpuSensors> gpus)
    {
        var temperatures = gpus;
        var counts = temperatures
            .GroupBy(t => t.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var readings = new List<GpuReading>();
        foreach (var gpu in temperatures)
        {
            var key = gpu.Name.Trim();
            seen[key] = seen.GetValueOrDefault(key) + 1;
            if (gpu.Celsius is not { } c)
                continue;
            readings.Add(new GpuReading(key, c, counts[key] > 1 ? $"{key} #{seen[key]}" : key, gpu.LoadPercent, gpu.FanRpm, gpu.FanPercent));
        }

        return readings;
    }

    /// <summary>The hottest reading (the first one on a tie), or null when there is none.</summary>
    public static GpuReading? Hottest(IReadOnlyList<GpuReading> readings) =>
        readings.Count == 0 ? null : readings.Aggregate((a, b) => b.Celsius > a.Celsius ? b : a);
}
