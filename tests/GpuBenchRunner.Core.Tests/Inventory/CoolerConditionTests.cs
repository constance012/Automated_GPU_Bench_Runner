using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Inventory;
using static GpuBenchRunner.Core.Tests.Inventory.InventorySheetTests;
using static GpuBenchRunner.Core.Tests.Inventory.InventoryServiceTests;

namespace GpuBenchRunner.Core.Tests.Inventory;

public class CoolerConditionTests
{
    // The shape of spreadsheets.get with fields=sheets.data.rowData.values.dataValidation, as the inventory sheet
    // answers for a Cooler Condition cell.
    private const string ChoicesJson = """
        {"sheets":[{"data":[{"rowData":[{"values":[{"dataValidation":{"condition":{"type":"ONE_OF_LIST","values":[
          {"userEnteredValue":"Good"},{"userEnteredValue":"Rough fans"},{"userEnteredValue":"Broken fan blades"},
          {"userEnteredValue":"1 fan not spinning"},{"userEnteredValue":"2 fans not spinning"},{"userEnteredValue":"No fans spinning"},
          {"userEnteredValue":"Missing fans"},{"userEnteredValue":"Missing cooler"},{"userEnteredValue":"Passive"},{"userEnteredValue":"Unknown"}]},
          "showCustomUi":true,"strict":true}}]}]}]}]}
        """;

    [Fact]
    public void The_cells_drop_down_choices_are_read_in_the_sheets_order()
    {
        Assert.Equal(
            ["Good", "Rough fans", "Broken fan blades", "1 fan not spinning", "2 fans not spinning", "No fans spinning", "Missing fans", "Missing cooler", "Passive", "Unknown"],
            GoogleSheetsApi.ParseChoices(ChoicesJson));
    }

    [Theory]
    [InlineData("""{"sheets":[{"data":[{"rowData":[{"values":[{}]}]}]}]}""")]
    [InlineData("""{"sheets":[{"data":[{"rowData":[{"values":[{"dataValidation":{"condition":{"type":"BOOLEAN"}}}]}]}]}]}""")]
    [InlineData("""{"sheets":[{"data":[{}]}]}""")]
    public void A_cell_without_a_list_drop_down_has_no_choices(string json) =>
        Assert.Empty(GoogleSheetsApi.ParseChoices(json));

    [Fact]
    public async Task The_choices_come_from_the_cards_own_Cooler_Condition_cell()
    {
        var api = new FakeSheets(Tab(
            Row("GPU-001", "Palit", "GTX 960", "", "Unknown", "Palit-960"),
            Row("GPU-002", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini")))
        {
            Choices = ["Good", "Passive"],
        };

        var choices = await Service(api).CoolerChoicesAsync("Zotac-750Ti-Mini");

        Assert.Equal(["Good", "Passive"], choices);
        Assert.Equal(["'MAIN LIST'!L4"], api.ChoiceCells);
    }

    [Fact]
    public async Task A_change_is_written_to_the_cards_cell_found_again_by_Card_ID()
    {
        var api = new FakeSheets(Tab(
            Row("GPU-001", "Palit", "GTX 960", "", "Unknown", "Palit-960"),
            Row("GPU-002", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini")))
        {
            FailWrites = 1,
        };

        var row = await Service(api).WriteCoolerAsync("Zotac-750Ti-Mini", "Rough fans");

        Assert.Equal(4, row);
        var write = Assert.Single(Assert.Single(api.Writes));
        Assert.Equal(("'MAIN LIST'!L4", (object)"Rough fans"), (write.Range, write.Value));
    }

    [Fact]
    public async Task A_card_no_longer_in_the_sheet_is_an_error()
    {
        var api = new FakeSheets(Tab(Row("GPU-001", "Palit", "GTX 960", "", "Unknown", "Palit-960")));

        await Assert.ThrowsAsync<InventoryException>(() => Service(api).WriteCoolerAsync("Gone-1", "Good"));
        await Assert.ThrowsAsync<InventoryException>(() => Service(api).CoolerChoicesAsync("Gone-1"));
    }

    private static InventoryService Service(FakeSheets api) => new(api, new InventoryConfig(), retryDelay: TimeSpan.FromMilliseconds(1));
}
