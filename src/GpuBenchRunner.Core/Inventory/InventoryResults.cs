using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.Core.Inventory;

/// <summary>The Overall Condition values the runner reads or writes (the sheet's drop-down has more).</summary>
public static class InventoryValues
{
    public const string FullyFunctional = "Fully Functional";
    public const string Unstable = "Unstable";
    public const string Unknown = "Unknown";

    /// <summary>The Cooler Condition of a card without fans, which FurMark would overheat.</summary>
    public const string Passive = "Passive";

    /// <summary>True for a condition that means a defect found before (anything but Unknown, Fully Functional or blank).</summary>
    public static bool IsDefective(string? condition) =>
        !string.IsNullOrWhiteSpace(condition) &&
        !condition.Trim().Equals(Unknown, StringComparison.OrdinalIgnoreCase) &&
        !condition.Trim().Equals(FullyFunctional, StringComparison.OrdinalIgnoreCase);

    public static bool IsPassive(string? cooler) =>
        cooler?.Trim().Equals(Passive, StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>
/// What a job writes to the card's row: each step's checkbox, Cleaned?, and Stable? with Overall Condition.
/// </summary>
/// <param name="Steps">The checkbox value for each step that ran (step id → ticked); steps that did not run are absent.</param>
/// <param name="Stable">Stable?, or null to leave it (and Overall Condition) as they are.</param>
public sealed record InventoryResults(IReadOnlyDictionary<string, bool> Steps, bool? Stable)
{
    /// <summary>The steps Stable? needs, all ticked on the form and passed in the same job. FurMark is not one of them.</summary>
    public static readonly IReadOnlyList<string> StabilitySteps = ["gpuz", "occt", "heaven"];

    /// <summary>Always ticked when results are written: the runner is only used on cleaned cards.</summary>
    public bool Cleaned => true;

    /// <summary>Overall Condition to write, or null to leave it.</summary>
    public string? Condition => Stable switch
    {
        true => InventoryValues.FullyFunctional,
        false => InventoryValues.Unstable,
        null => null,
    };

    /// <summary>What is written, for the console: "POST? ticked, VRAM Test? unticked, Cleaned? ticked, ...".</summary>
    public string Describe(Config.InventoryColumns columns)
    {
        var parts = Steps
            .Where(s => columns.ForStep(s.Key) is not null)
            .Select(s => $"{columns.ForStep(s.Key)} {(s.Value ? "ticked" : "unticked")}")
            .Append($"{columns.Cleaned} ticked")
            .ToList();
        if (Stable is { } stable)
        {
            parts.Add($"{columns.Stable} {(stable ? "ticked" : "unticked")}");
            parts.Add($"{columns.Condition} {Condition}");
        }

        return string.Join(", ", parts);
    }

    /// <summary>
    /// The results to write for a finished job, or null when nothing is written (the operator cancelled it).
    /// </summary>
    /// <remarks>
    /// A passed step ticks its checkbox and a failed one unticks it (even if an earlier run ticked it); a step that did
    /// not run leaves it. Stable? and Overall Condition come from this job only, and only when the job included GPU-Z,
    /// OCCT and Heaven: Stable when all three passed, Unstable otherwise (e.g. one crashed or the watchdog aborted it).
    /// </remarks>
    public static InventoryResults? From(JobResult result)
    {
        if (result.Outcome == JobOutcome.Cancelled)
            return null;

        var steps = result.Steps
            .Where(s => s.Value != StepResult.NotRun)
            .ToDictionary(s => s.Key, s => s.Value == StepResult.Passed, StringComparer.OrdinalIgnoreCase);

        bool? stable = StabilitySteps.All(result.Steps.ContainsKey)
            ? StabilitySteps.All(id => result.Steps[id] == StepResult.Passed)
            : null;

        return new InventoryResults(steps, stable);
    }
}
