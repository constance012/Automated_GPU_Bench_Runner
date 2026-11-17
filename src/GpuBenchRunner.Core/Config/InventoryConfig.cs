using System.Text.RegularExpressions;

namespace GpuBenchRunner.Core.Config;

/// <summary>
/// The Google inventory spreadsheet: one row per card, found by its Card ID. The runner reads a card into the form and
/// writes each step's result back. It signs in as a Google service account whose JSON key file stays on this PC.
/// </summary>
public sealed partial class InventoryConfig
{
    /// <summary>The key file's name in <see cref="AppPaths.UserDataDir"/> when <see cref="ServiceAccountKeyPath"/> is empty.</summary>
    public const string DefaultKeyFileName = "google-service-account.json";

    /// <summary>The spreadsheet's ID (or its whole link). Empty = no sheet: cards are typed and nothing is written.</summary>
    public string SpreadsheetId { get; set; } = string.Empty;

    /// <summary>The tab holding one row per card.</summary>
    public string SheetName { get; set; } = "MAIN LIST";

    /// <summary>The row holding the column names (1-based); cards start on the next row.</summary>
    public int HeaderRow { get; set; } = 2;

    /// <summary>The service account's JSON key. Empty = <see cref="DefaultKeyFileName"/> in %LocalAppData%\GpuBenchRunner.</summary>
    public string ServiceAccountKeyPath { get; set; } = string.Empty;

    /// <summary>Column names in the header row; columns are found by name, so they may move.</summary>
    public InventoryColumns Columns { get; set; } = new();

    public string ResolveKeyPath() =>
        string.IsNullOrWhiteSpace(ServiceAccountKeyPath)
            ? Path.Combine(AppPaths.UserDataDir, DefaultKeyFileName)
            : Environment.ExpandEnvironmentVariables(ServiceAccountKeyPath.Trim());

    /// <summary>The spreadsheet ID from an ID or a <c>docs.google.com/spreadsheets/d/&lt;id&gt;/...</c> link.</summary>
    public static string ParseSpreadsheetId(string? idOrLink)
    {
        var text = idOrLink?.Trim() ?? string.Empty;
        var match = SpreadsheetLinkRegex().Match(text);
        return match.Success ? match.Groups[1].Value : text;
    }

    [GeneratedRegex(@"/spreadsheets/d/([A-Za-z0-9_-]+)")]
    private static partial Regex SpreadsheetLinkRegex();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(SheetName))
            errors.Add("inventory.sheetName is empty.");
        if (HeaderRow < 1)
            errors.Add("inventory.headerRow must be 1 or more.");
        foreach (var (key, name) in Columns.All())
        {
            if (string.IsNullOrWhiteSpace(name))
                errors.Add($"inventory.columns.{key} is empty.");
        }

        return errors;
    }
}

/// <summary>The header names of the columns the runner reads or writes.</summary>
public sealed class InventoryColumns
{
    public string CardId { get; set; } = "Card ID";

    public string Manufacturer { get; set; } = "Manufacturer";

    public string Model { get; set; } = "Model";

    public string Variant { get; set; } = "Variant";

    public string Condition { get; set; } = "Overall Condition";

    public string Cooler { get; set; } = "Cooler Condition";

    /// <summary>Ticked by the GPU-Z step.</summary>
    public string Post { get; set; } = "POST?";

    /// <summary>Ticked by the FurMark step.</summary>
    public string StressTest { get; set; } = "Stress Test?";

    /// <summary>Ticked by the OCCT step.</summary>
    public string VramTest { get; set; } = "VRAM Test?";

    /// <summary>Ticked by the Heaven step.</summary>
    public string Benchmark { get; set; } = "Benchmark?";

    /// <summary>Always ticked when results are written: the runner is only used on cleaned cards.</summary>
    public string Cleaned { get; set; } = "Cleaned?";

    /// <summary>Ticked when POST?, VRAM Test? and Benchmark? all pass in one job.</summary>
    public string Stable { get; set; } = "Stable?";

    /// <summary>The checkbox column a step ticks; null for a step with none.</summary>
    public string? ForStep(string stepId) => stepId.ToLowerInvariant() switch
    {
        "gpuz" => Post,
        "furmark" => StressTest,
        "occt" => VramTest,
        "heaven" => Benchmark,
        _ => null,
    };

    internal IEnumerable<(string Key, string Name)> All() =>
    [
        (nameof(CardId), CardId), (nameof(Manufacturer), Manufacturer), (nameof(Model), Model), (nameof(Variant), Variant),
        (nameof(Condition), Condition), (nameof(Cooler), Cooler), (nameof(Post), Post), (nameof(StressTest), StressTest),
        (nameof(VramTest), VramTest), (nameof(Benchmark), Benchmark), (nameof(Cleaned), Cleaned), (nameof(Stable), Stable),
    ];
}
