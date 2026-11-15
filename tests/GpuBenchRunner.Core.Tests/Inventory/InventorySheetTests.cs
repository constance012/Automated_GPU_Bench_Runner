using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Inventory;

namespace GpuBenchRunner.Core.Tests.Inventory;

public class InventorySheetTests
{
    /// <summary>The inventory tab's header row (row 2), in the sheet's order: POST? is column O, Stable? T.</summary>
    internal static readonly string[] Header =
    [
        "No.", "Manufacturer", "Model", "Variant", "Overall Condition", "Card ID", "Tier", "VRAM Size (Gb)", "VRAM Type",
        "Memory Bus", "Brand", "Cooler Condition", "IO Port Types", "IO Ports Condition", "POST?", "Stress Test?",
        "VRAM Test?", "Benchmark?", "Cleaned?", "Stable?", "LISTED?", "SOLD?",
    ];

    /// <summary>A card row in the header's order; rows end at their last filled cell, as the API returns them.</summary>
    internal static string[] Row(string no, string maker, string model, string variant, string condition, string cardId,
        string cooler = "Good", params string[] checkboxes) =>
        [no, maker, model, variant, condition, cardId, "C - Entry-level", "1", "GDDR5", "128", "NVIDIA", cooler, "DVI", "", .. checkboxes];

    internal static List<IReadOnlyList<string>> Tab(params string[][] cards) =>
        [["", "", "", "", "", "", "", "Title"], Header, .. cards];

    private static InventorySheet Sheet(params string[][] cards) => new(new InventoryConfig(), Tab(cards));

    [Fact]
    public void A_card_is_read_by_its_Card_ID()
    {
        var sheet = Sheet(
            Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini"),
            Row("GPU-002", "Palit", "GTX 960", "", "Unstable", "Palit-960", "Passive", "TRUE", "FALSE", "TRUE", "FALSE", "TRUE", "FALSE"));

        var lookup = sheet.Find("Palit-960");

        var card = lookup.Card!;
        Assert.Equal(1, lookup.Matches);
        Assert.Equal(4, card.RowNumber); // title, header, then cards from row 3
        Assert.Equal(("Palit", "GTX 960", "", "Unstable"), (card.Manufacturer, card.Model, card.Variant, card.Condition));
        Assert.True(card.IsPassive);
        Assert.True(card.IsDefective);
        Assert.Equal(new Dictionary<string, bool> { ["gpuz"] = true, ["furmark"] = false, ["occt"] = true, ["heaven"] = false }, card.Steps);
    }

    [Fact]
    public void Lookup_ignores_case_and_spaces_and_blank_checkboxes_read_as_unticked()
    {
        var sheet = Sheet(Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini"));

        var card = sheet.Find("  zotac-750ti-MINI ").Card!;

        Assert.Equal("Zotac-750Ti-Mini", card.CardId);
        Assert.All(card.Steps.Values, Assert.False);
        Assert.False(card.IsPassive);
    }

    [Fact]
    public void A_duplicated_Card_ID_returns_the_first_row_and_the_count()
    {
        var sheet = Sheet(
            Row("GPU-001", "HP", "GTX 460", "BlowerFan", "Unknown", "HP-460-BlowerFan"),
            Row("GPU-002", "HP", "GTX 460", "Other", "Unknown", "HP-460-BlowerFan"),
            Row("GPU-003", "HP", "GTX 460", "BlowerFan", "Unknown", "HP-460-BlowerFan-2"));

        var lookup = sheet.Find("HP-460-BlowerFan");

        Assert.Equal(2, lookup.Matches);
        Assert.Equal(3, lookup.Card!.RowNumber);
        Assert.Equal("BlowerFan", lookup.Card.Variant);
    }

    [Fact]
    public void An_unknown_Card_ID_finds_nothing()
    {
        var lookup = Sheet(Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini")).Find("Zotac-750Ti");

        Assert.Null(lookup.Card);
        Assert.Equal(0, lookup.Matches);
    }

    [Fact]
    public void A_model_with_a_question_mark_is_uncertain()
    {
        var card = Sheet(Row("GPU-001", "OEM", "GTX 760 OEM?", "", "Unknown", "OEM-760")).Find("OEM-760").Card!;

        Assert.True(card.ModelIsUncertain);
    }

    [Fact]
    public void Updates_land_in_the_card_row_under_their_columns()
    {
        var sheet = Sheet(Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini"));
        var results = new InventoryResults(new Dictionary<string, bool> { ["gpuz"] = true, ["furmark"] = false, ["occt"] = true, ["heaven"] = true }, Stable: true);

        var updates = sheet.BuildUpdates(3, results);

        Assert.Equal(
        [
            new CellUpdate("'MAIN LIST'!O3", true),
            new CellUpdate("'MAIN LIST'!P3", false),
            new CellUpdate("'MAIN LIST'!Q3", true),
            new CellUpdate("'MAIN LIST'!R3", true),
            new CellUpdate("'MAIN LIST'!S3", true),
            new CellUpdate("'MAIN LIST'!T3", true),
            new CellUpdate("'MAIN LIST'!E3", "Fully Functional"),
        ], updates);
    }

    [Fact]
    public void Without_a_stability_verdict_only_the_step_boxes_and_Cleaned_are_written()
    {
        var sheet = Sheet(Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini"));

        var updates = sheet.BuildUpdates(3, new InventoryResults(new Dictionary<string, bool> { ["furmark"] = true }, Stable: null));

        Assert.Equal([new CellUpdate("'MAIN LIST'!P3", true), new CellUpdate("'MAIN LIST'!S3", true)], updates);
    }

    [Fact]
    public void Columns_are_found_by_name_wherever_they_are()
    {
        // Overall Condition moved to the end; header names differ in case and spacing.
        List<IReadOnlyList<string>> rows =
        [
            [" card id ", "manufacturer", "MODEL", "Variant", "Cooler Condition", "POST?", "Stress Test?", "VRAM Test?", "Benchmark?", "Cleaned?", "Stable?", "Overall Condition"],
            ["Zotac-750Ti-Mini", "Zotac", "GTX 750 Ti", "Mini", "Good", "TRUE", "", "", "", "", "", "Unknown"],
        ];
        var sheet = new InventorySheet(new InventoryConfig { HeaderRow = 1 }, rows);

        var card = sheet.Find("Zotac-750Ti-Mini").Card!;
        var updates = sheet.BuildUpdates(card.RowNumber, new InventoryResults(new Dictionary<string, bool>(), Stable: false));

        Assert.Equal(2, card.RowNumber);
        Assert.True(card.Steps["gpuz"]);
        Assert.Contains(new CellUpdate("'MAIN LIST'!L2", "Unstable"), updates);
    }

    [Fact]
    public void A_missing_column_is_named()
    {
        var header = Header.Where(h => h != "Stable?" && h != "Card ID").ToArray();

        var ex = Assert.Throws<InventoryException>(() => new InventorySheet(new InventoryConfig(), [[], header]));

        Assert.Contains("\"Card ID\"", ex.Message);
        Assert.Contains("\"Stable?\"", ex.Message);
        Assert.False(ex.IsTransient);
    }

    [Fact]
    public void A_tab_shorter_than_its_header_row_is_reported()
    {
        Assert.Throws<InventoryException>(() => new InventorySheet(new InventoryConfig(), [["title"]]));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(14, "O")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(51, "AZ")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void Column_letters(int index, string letters) => Assert.Equal(letters, InventorySheet.ColumnLetters(index));

    [Fact]
    public void Tab_names_are_quoted_for_A1_ranges()
    {
        Assert.Equal("'MAIN LIST'", InventorySheet.TabRange("MAIN LIST"));
        Assert.Equal("'Bob''s cards'", InventorySheet.TabRange("Bob's cards"));
    }

    [Theory]
    [InlineData("https://docs.google.com/spreadsheets/d/1AbC-d_9/edit?usp=sharing", "1AbC-d_9")]
    [InlineData("https://docs.google.com/spreadsheets/d/1AbC-d_9", "1AbC-d_9")]
    [InlineData("  1AbC-d_9  ", "1AbC-d_9")]
    [InlineData("", "")]
    public void Spreadsheet_ID_from_a_link_or_an_ID(string input, string id) =>
        Assert.Equal(id, InventoryConfig.ParseSpreadsheetId(input));
}
