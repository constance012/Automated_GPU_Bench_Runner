using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Inventory;
using static GpuBenchRunner.Core.Tests.Inventory.InventorySheetTests;

namespace GpuBenchRunner.Core.Tests.Inventory;

public class CardSuggestionsTests
{
    private static readonly CardSummary[] Cards =
    [
        new("Zotac-750Ti-Mini", "GTX 750 Ti", "Unknown"),
        new("Gigabyte-1080Ti-AorusXtreme", "GTX 1080 Ti", "Fully Functional"),
        new("Palit-960", "GTX 960", "Unstable"),
        new("MSI-1080-GamingX", "GTX 1080", "Unknown"),
        new("1080-Founders", "GTX 1080", "Unknown"),
    ];

    private static string[] Ids(IEnumerable<CardSummary> cards) => cards.Select(c => c.CardId).ToArray();

    [Fact]
    public void Text_anywhere_in_the_ID_matches_ignoring_case_with_IDs_starting_with_it_first()
    {
        Assert.Equal(["1080-Founders", "Gigabyte-1080Ti-AorusXtreme", "MSI-1080-GamingX"], Ids(CardSuggestions.Match(Cards, "1080")));
        Assert.Equal(["Gigabyte-1080Ti-AorusXtreme"], Ids(CardSuggestions.Match(Cards, "  aorus ")));
        Assert.Equal(["Zotac-750Ti-Mini", "Gigabyte-1080Ti-AorusXtreme"], Ids(CardSuggestions.Match(Cards, "TI-")));
    }

    [Fact]
    public void Earlier_brands_and_models_match_the_same_way_most_recent_first()
    {
        string[] models = ["RX 580", "GTX 1080 Ti", "gtx 960", "RTX 2080", "GTX 750 Ti"];

        Assert.Equal(["GTX 1080 Ti", "gtx 960", "GTX 750 Ti"], CardSuggestions.Match(models, "gtx"));
        Assert.Equal(["GTX 1080 Ti", "RTX 2080"], CardSuggestions.Match(models, "080"));
        Assert.Equal(["GTX 1080 Ti", "GTX 750 Ti"], CardSuggestions.Match(models, " ti"));
        Assert.Empty(CardSuggestions.Match(models, " "));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Sapphire")]
    public void Blank_or_unknown_text_suggests_nothing(string typed) =>
        Assert.Empty(CardSuggestions.Match(Cards, typed));

    [Fact]
    public void At_most_a_dozen_are_suggested()
    {
        var many = Enumerable.Range(1, 40).Select(i => new CardSummary($"Palit-960-{i}", "GTX 960", "Unknown")).ToList();

        Assert.Equal(CardSuggestions.MaxShown, CardSuggestions.Match(many, "960").Count);
    }

    [Fact]
    public void The_sheet_lists_every_Card_ID_once_in_sheet_order_skipping_blank_ones()
    {
        var sheet = new InventorySheet(new InventoryConfig(), Tab(
            Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini"),
            Row("GPU-002", "Palit", "GTX 960", "", "", ""),
            Row("GPU-003", "HP", "GTX 460", "BlowerFan", "Unstable", " HP-460-BlowerFan "),
            Row("GPU-004", "HP", "GTX 460", "BlowerFan", "Fully Functional", "hp-460-blowerfan")));

        Assert.Equal(
            [new CardSummary("Zotac-750Ti-Mini", "GTX 750 Ti", "Unknown"), new CardSummary("HP-460-BlowerFan", "GTX 460", "Unstable")],
            sheet.ListCards());
    }

    [Fact]
    public void The_saved_list_is_used_only_for_the_sheet_it_came_from()
    {
        var dir = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Null(CardListCache.Load(dir, "sheet-1", "MAIN LIST"));

            var path = CardListCache.Save(dir, "sheet-1", "MAIN LIST", Cards, new DateTimeOffset(2026, 11, 16, 10, 0, 0, TimeSpan.Zero));

            Assert.Equal(Path.Combine(dir, CardListCache.FileName), path);
            var saved = CardListCache.Load(dir, "sheet-1", "main list")!;
            Assert.Equal(Cards, saved.Cards);
            Assert.Equal(new DateTimeOffset(2026, 11, 16, 10, 0, 0, TimeSpan.Zero), saved.Updated);
            Assert.Null(CardListCache.Load(dir, "sheet-2", "MAIN LIST"));
            Assert.Null(CardListCache.Load(dir, "sheet-1", "Investment & Profit"));

            File.WriteAllText(path, "{ not json");
            Assert.Null(CardListCache.Load(dir, "sheet-1", "MAIN LIST"));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }
}
