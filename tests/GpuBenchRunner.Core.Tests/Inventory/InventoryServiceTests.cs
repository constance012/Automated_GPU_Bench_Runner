using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Inventory;
using static GpuBenchRunner.Core.Tests.Inventory.InventorySheetTests;

namespace GpuBenchRunner.Core.Tests.Inventory;

public class InventoryServiceTests
{
    private static readonly InventoryResults Results =
        new(new Dictionary<string, bool> { ["gpuz"] = true, ["occt"] = true, ["heaven"] = true }, Stable: true);

    private static InventoryService Service(FakeSheets api) => new(api, new InventoryConfig(), retryDelay: TimeSpan.FromMilliseconds(1));

    [Fact]
    public async Task Loading_reads_the_tab_and_finds_the_card()
    {
        var api = new FakeSheets(Tab(Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini")));

        var lookup = await Service(api).LoadAsync("Zotac-750Ti-Mini");

        Assert.Equal("GTX 750 Ti", lookup.Card!.Model);
        Assert.Equal(["'MAIN LIST'"], api.RangesRead);
    }

    [Fact]
    public async Task Writing_finds_the_card_again_in_case_the_sheet_was_sorted()
    {
        // Loaded at row 3; since then a card was added above it.
        var api = new FakeSheets(Tab(
            Row("GPU-001", "Palit", "GTX 960", "", "Unknown", "Palit-960"),
            Row("GPU-002", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini")));

        var row = await Service(api).WriteAsync("Zotac-750Ti-Mini", Results);

        Assert.Equal(4, row);
        Assert.All(Assert.Single(api.Writes), u => Assert.EndsWith("4", u.Range));
    }

    [Fact]
    public async Task A_transient_failure_is_tried_again()
    {
        var api = new FakeSheets(Tab(Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini"))) { FailWrites = 2 };
        var retries = new List<int>();

        await Service(api).WriteAsync("Zotac-750Ti-Mini", Results, (attempt, _) => retries.Add(attempt));

        Assert.Equal([1, 2], retries);
        Assert.Single(api.Writes);
    }

    [Fact]
    public async Task Three_failed_attempts_give_up_with_the_last_error()
    {
        var api = new FakeSheets(Tab(Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini"))) { FailWrites = 5 };
        var retries = new List<int>();

        var ex = await Assert.ThrowsAsync<InventoryException>(() =>
            Service(api).WriteAsync("Zotac-750Ti-Mini", Results, (attempt, _) => retries.Add(attempt)));

        Assert.True(ex.IsTransient);
        Assert.Equal([1, 2], retries);
        Assert.Equal(3, api.WriteAttempts);
        Assert.Empty(api.Writes);
    }

    [Fact]
    public async Task A_setup_problem_is_not_tried_again()
    {
        var api = new FakeSheets(Tab()) { ReadError = new InventoryException("Google Sheets answered 403: The caller does not have permission.") };

        await Assert.ThrowsAsync<InventoryException>(() => Service(api).WriteAsync("Zotac-750Ti-Mini", Results));

        Assert.Equal(1, api.Reads);
    }

    [Fact]
    public async Task A_card_gone_from_the_sheet_is_not_written()
    {
        var api = new FakeSheets(Tab(Row("GPU-001", "Palit", "GTX 960", "", "Unknown", "Palit-960")));

        var ex = await Assert.ThrowsAsync<InventoryException>(() => Service(api).WriteAsync("Zotac-750Ti-Mini", Results));

        Assert.Contains("no longer in the sheet", ex.Message);
        Assert.Empty(api.Writes);
    }

    [Fact]
    public async Task Every_read_of_the_sheet_brings_the_card_list_for_the_suggestions()
    {
        var api = new FakeSheets(Tab(
            Row("GPU-001", "Zotac", "GTX 750 Ti", "Mini", "Unknown", "Zotac-750Ti-Mini"),
            Row("GPU-002", "Palit", "GTX 960", "", "Unstable", "Palit-960")));
        var service = Service(api);
        var heard = new List<IReadOnlyList<CardSummary>>();
        service.CardsRead += heard.Add;

        var listed = await service.ListCardsAsync();
        await service.LoadAsync("Palit-960");
        await service.WriteAsync("Palit-960", Results);

        Assert.Equal(["Zotac-750Ti-Mini", "Palit-960"], listed.Select(c => c.CardId));
        Assert.Equal(3, heard.Count);
        Assert.All(heard, cards => Assert.Equal(listed, cards));
    }

    internal sealed class FakeSheets(List<IReadOnlyList<string>> rows) : ISheetsApi
    {
        public string Account => "runner@bench.iam.gserviceaccount.com";

        public List<string> RangesRead { get; } = [];

        public List<IReadOnlyList<CellUpdate>> Writes { get; } = [];

        public int Reads { get; private set; }

        public int WriteAttempts { get; private set; }

        public int FailWrites { get; init; }

        public InventoryException? ReadError { get; init; }

        public Task<IReadOnlyList<IReadOnlyList<string>>> GetRowsAsync(string range, CancellationToken cancellationToken = default)
        {
            Reads++;
            RangesRead.Add(range);
            if (ReadError is not null)
                throw ReadError;
            return Task.FromResult<IReadOnlyList<IReadOnlyList<string>>>(rows);
        }

        public IReadOnlyList<string> Choices { get; init; } = [];

        public List<string> ChoiceCells { get; } = [];

        public Task<IReadOnlyList<string>> GetChoicesAsync(string cell, CancellationToken cancellationToken = default)
        {
            ChoiceCells.Add(cell);
            return Task.FromResult(Choices);
        }

        public Task UpdateCellsAsync(IReadOnlyList<CellUpdate> updates, CancellationToken cancellationToken = default)
        {
            if (++WriteAttempts <= FailWrites)
                throw new InventoryException("Could not reach Google Sheets: No such host is known.") { IsTransient = true };
            Writes.Add(updates);
            return Task.CompletedTask;
        }
    }
}
