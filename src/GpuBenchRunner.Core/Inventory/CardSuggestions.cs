using System.Text.Json;
using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Inventory;

/// <summary>One card in the Card ID suggestions: its ID, with the model and Overall Condition shown beside it.</summary>
public sealed record CardSummary(string CardId, string Model, string Condition);

/// <summary>Picks the Card IDs to suggest for what the operator typed.</summary>
public static class CardSuggestions
{
    /// <summary>Most suggestions shown at once; typing more narrows them down.</summary>
    public const int MaxShown = 12;

    /// <summary>
    /// The cards whose Card ID contains <paramref name="typed"/> anywhere, ignoring case and surrounding spaces: those
    /// that start with it first, each group in sheet order. Nothing is suggested for blank text.
    /// </summary>
    public static IReadOnlyList<CardSummary> Match(IReadOnlyList<CardSummary> cards, string typed, int max = MaxShown)
    {
        var text = typed.Trim();
        if (text.Length == 0)
            return [];

        var starting = new List<CardSummary>();
        var containing = new List<CardSummary>();
        foreach (var card in cards)
        {
            var at = card.CardId.IndexOf(text, StringComparison.OrdinalIgnoreCase);
            if (at == 0)
                starting.Add(card);
            else if (at > 0)
                containing.Add(card);
        }

        return starting.Concat(containing).Take(max).ToList();
    }
}

/// <summary>
/// The Card ID list saved between runs (<c>inventory-cards.json</c> in <see cref="AppPaths.UserDataDir"/>, next to the
/// form history), so suggestions work as soon as the form opens and when the sheet can't be reached. It remembers
/// which sheet it came from: a list from another sheet is not used.
/// </summary>
public sealed class CardListCache
{
    public const string FileName = "inventory-cards.json";

    public string SpreadsheetId { get; set; } = string.Empty;

    public string SheetName { get; set; } = string.Empty;

    public DateTimeOffset Updated { get; set; }

    public List<CardSummary> Cards { get; set; } = [];

    /// <summary>The saved list for this sheet and tab, or null when there is none (or it is unreadable).</summary>
    public static CardListCache? Load(string dir, string spreadsheetId, string sheetName)
    {
        var path = Path.Combine(dir, FileName);
        try
        {
            if (!File.Exists(path))
                return null;
            var cache = JsonSerializer.Deserialize<CardListCache>(File.ReadAllText(path), ConfigLoader.JsonOptions);
            return cache is not null &&
                   cache.SpreadsheetId == spreadsheetId &&
                   cache.SheetName.Equals(sheetName, StringComparison.OrdinalIgnoreCase)
                ? cache
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Saves the list read from the sheet; returns the file's path.</summary>
    public static string Save(string dir, string spreadsheetId, string sheetName, IReadOnlyList<CardSummary> cards, DateTimeOffset updated)
    {
        var cache = new CardListCache { SpreadsheetId = spreadsheetId, SheetName = sheetName, Updated = updated, Cards = [.. cards] };
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName);
        File.WriteAllText(path, JsonSerializer.Serialize(cache, ConfigLoader.JsonOptions));
        return path;
    }
}
