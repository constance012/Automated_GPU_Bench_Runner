using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Inventory;

/// <summary>Loads cards from the inventory sheet and writes job results back, trying again when Google is unreachable.</summary>
public sealed class InventoryService(ISheetsApi api, InventoryConfig config, TimeSpan? retryDelay = null)
{
    /// <summary>Attempts per write before the results are kept for the Write results button.</summary>
    public const int WriteAttempts = 3;

    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromSeconds(3);

    public string Account => api.Account;

    /// <summary>
    /// Raised with the sheet's card list every time the tab is read (loading a card, writing results, listing the
    /// cards), so the suggestions stay current at no extra cost. Raised on whatever thread the read finished on.
    /// </summary>
    public event Action<IReadOnlyList<CardSummary>>? CardsRead;

    /// <summary>Reads every card for the Card ID suggestions (also raises <see cref="CardsRead"/>).</summary>
    public async Task<IReadOnlyList<CardSummary>> ListCardsAsync(CancellationToken cancellationToken = default)
    {
        var sheet = await ReadAsync(cancellationToken).ConfigureAwait(false);
        return sheet.ListCards();
    }

    /// <summary>Looks a card up by its Card ID: the first matching row, and how many rows matched.</summary>
    public async Task<CardLookup> LoadAsync(string cardId, CancellationToken cancellationToken = default)
    {
        var sheet = await ReadAsync(cancellationToken).ConfigureAwait(false);
        return sheet.Find(cardId);
    }

    /// <summary>
    /// Writes a job's results to the card's row, found again by its Card ID (sorting the sheet may have moved it). A
    /// transient failure is tried again, <see cref="WriteAttempts"/> times in all; <paramref name="onRetry"/> hears about
    /// each failed attempt that is followed by another. Returns the row written.
    /// </summary>
    public async Task<int> WriteAsync(
        string cardId,
        InventoryResults results,
        Action<int, InventoryException>? onRetry = null,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var sheet = await ReadAsync(cancellationToken).ConfigureAwait(false);
                var lookup = sheet.Find(cardId);
                if (lookup.Card is not { } card)
                    throw new InventoryException($"Card ID \"{cardId}\" is no longer in the sheet; nothing was written.");

                await api.UpdateCellsAsync(sheet.BuildUpdates(card.RowNumber, results), cancellationToken).ConfigureAwait(false);
                return card.RowNumber;
            }
            catch (InventoryException ex) when (ex.IsTransient && attempt < WriteAttempts)
            {
                onRetry?.Invoke(attempt, ex);
                await Task.Delay(_retryDelay * attempt, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<InventorySheet> ReadAsync(CancellationToken cancellationToken)
    {
        var rows = await api.GetRowsAsync(InventorySheet.TabRange(config.SheetName), cancellationToken).ConfigureAwait(false);
        var sheet = new InventorySheet(config, rows);
        CardsRead?.Invoke(sheet.ListCards());
        return sheet;
    }
}
