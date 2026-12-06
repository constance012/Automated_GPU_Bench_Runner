using System.Text.Json;

namespace GpuBenchRunner.Core.Config;

/// <summary>A named choice of steps to tick, e.g. "Functional" = GPU-Z, OCCT and Heaven.</summary>
public sealed record StepSet(string Name, IReadOnlyList<string> Steps)
{
    /// <summary>True when <paramref name="ticked"/> is exactly this set's steps, in any order.</summary>
    public bool Matches(IEnumerable<string> ticked) =>
        new HashSet<string>(Steps, StringComparer.OrdinalIgnoreCase).SetEquals(ticked);
}

/// <summary>
/// The step sets on the Steps tab: six ready-made ones that ship with the runner, then the operator's own, saved in
/// <c>step-sets.json</c> in the runner's data folder (never in the repo).
/// </summary>
public static class StepSets
{
    public const string FileName = "step-sets.json";

    public static IReadOnlyList<StepSet> BuiltIn { get; } =
    [
        new("Full", ["gpuz", "furmark", "occt", "heaven", "game"]),
        new("Quick check", ["gpuz", "game"]),
        new("Functional", ["gpuz", "occt", "heaven"]),
        new("Benchmark check", ["gpuz", "heaven", "game"]),
        new("Temperature check", ["furmark"]),
        new("None", []),
    ];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static bool IsBuiltIn(string name) => BuiltIn.Any(s => s.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The operator's sets in <paramref name="dataDir"/>; empty when there is no file.</summary>
    public static List<StepSet> LoadOwn(string dataDir)
    {
        var path = Path.Combine(dataDir, FileName);
        return File.Exists(path) ? JsonSerializer.Deserialize<List<StepSet>>(File.ReadAllText(path), Json) ?? [] : [];
    }

    public static void SaveOwn(string dataDir, IReadOnlyList<StepSet> own)
    {
        Directory.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, FileName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(own, Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>The ready-made sets then the operator's, in the order the drop-down lists them.</summary>
    public static IReadOnlyList<StepSet> All(IReadOnlyList<StepSet> own) => [.. BuiltIn, .. own];

    /// <summary>The first set whose steps are exactly <paramref name="ticked"/>, or null ("Custom").</summary>
    public static StepSet? Matching(IReadOnlyList<StepSet> sets, IEnumerable<string> ticked)
    {
        var list = ticked.ToList();
        return sets.FirstOrDefault(s => s.Matches(list));
    }

    /// <summary>
    /// Adds the operator's set, or replaces their set of the same name. A ready-made set's name is refused
    /// (<see cref="ArgumentException"/>), so those always mean the same steps.
    /// </summary>
    public static List<StepSet> WithOwn(IReadOnlyList<StepSet> own, StepSet set)
    {
        var name = set.Name.Trim();
        if (name.Length == 0)
            throw new ArgumentException("A step set needs a name.");
        if (IsBuiltIn(name))
            throw new ArgumentException($"\"{name}\" is one of the ready-made sets; pick another name.");

        var list = own.Where(s => !s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Add(set with { Name = name });
        return list;
    }
}
