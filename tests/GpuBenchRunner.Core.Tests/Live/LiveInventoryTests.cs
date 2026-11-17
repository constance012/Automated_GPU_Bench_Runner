using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Inventory;
using Xunit.Abstractions;

namespace GpuBenchRunner.Core.Tests.Live;

/// <summary>
/// Runs only when <c>GPUBENCHRUNNER_LIVE_SHEET</c> holds the inventory spreadsheet's ID and
/// <c>GPUBENCHRUNNER_LIVE_CARD</c> a Card ID in it; skipped otherwise, so a normal <c>dotnet test</c> never calls Google.
/// The key is read from <c>%LocalAppData%\GpuBenchRunner\google-service-account.json</c> (or
/// <c>GPUBENCHRUNNER_LIVE_SHEET_KEY</c>).
/// </summary>
public sealed class LiveSheetFactAttribute : FactAttribute
{
    public const string SheetVariable = "GPUBENCHRUNNER_LIVE_SHEET";
    public const string CardVariable = "GPUBENCHRUNNER_LIVE_CARD";
    public const string KeyVariable = "GPUBENCHRUNNER_LIVE_SHEET_KEY";

    public LiveSheetFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SheetVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(CardVariable)))
            Skip = $"Set {SheetVariable} (spreadsheet ID) and {CardVariable} (a Card ID) to run live sheet tests.";
        else if (!File.Exists(KeyPath))
            Skip = $"No service account key at {KeyPath}.";
    }

    public static string KeyPath =>
        Environment.GetEnvironmentVariable(KeyVariable) is { Length: > 0 } key
            ? key
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GpuBenchRunner", InventoryConfig.DefaultKeyFileName);
}

/// <summary>
/// Reads the real inventory sheet; never writes to it. Run with:
/// <c>$env:GPUBENCHRUNNER_LIVE_SHEET = '&lt;id&gt;'; $env:GPUBENCHRUNNER_LIVE_CARD = '&lt;Card ID&gt;'; dotnet test --filter LiveInventory</c>
/// </summary>
public class LiveInventoryTests(ITestOutputHelper output)
{
    [LiveSheetFact]
    public async Task A_card_loads_from_the_real_sheet()
    {
        using var http = new HttpClient();
        using var account = GoogleServiceAccount.Load(LiveSheetFactAttribute.KeyPath, http);
        var config = new InventoryConfig();
        var service = new InventoryService(new GoogleSheetsApi(http, account, Environment.GetEnvironmentVariable(LiveSheetFactAttribute.SheetVariable)!), config);
        var cardId = Environment.GetEnvironmentVariable(LiveSheetFactAttribute.CardVariable)!;

        var lookup = await service.LoadAsync(cardId);

        var card = Assert.IsType<InventoryCard>(lookup.Card);
        output.WriteLine($"Signed in as {account.Email}; {cardId}: row {card.RowNumber}, {lookup.Matches} match(es)");
        output.WriteLine($"{card.Manufacturer} | {card.Model} | {card.Variant} | {card.Condition} | cooler {card.Cooler}");
        output.WriteLine(string.Join(", ", card.Steps.Select(s => $"{config.Columns.ForStep(s.Key)} {s.Value}")));
        Assert.True(card.RowNumber > config.HeaderRow);
        Assert.False(string.IsNullOrWhiteSpace(card.Model));
    }
}
