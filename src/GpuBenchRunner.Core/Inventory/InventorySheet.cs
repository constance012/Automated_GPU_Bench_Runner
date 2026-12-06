using System.Text;
using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Inventory;

/// <summary>A problem with the inventory sheet: unreachable, not shared, a column missing.</summary>
public sealed class InventoryException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>True when trying again may help (network, Google busy); false for setup problems and missing cards.</summary>
    public bool IsTransient { get; init; }
}

/// <summary>One cell to write, as an A1 range such as <c>'MAIN LIST'!O95</c>, and its value (bool or string).</summary>
public sealed record CellUpdate(string Range, object Value);

/// <summary>A card's row as read from the sheet.</summary>
/// <param name="RowNumber">The sheet's 1-based row number.</param>
/// <param name="Steps">Each step's checkbox (step id → ticked), for the form's Passed boxes.</param>
public sealed record InventoryCard(
    string CardId,
    int RowNumber,
    string Manufacturer,
    string Model,
    string Variant,
    string Condition,
    string Cooler,
    IReadOnlyDictionary<string, bool> Steps)
{
    public bool IsPassive => InventoryValues.IsPassive(Cooler);

    public bool IsDefective => InventoryValues.IsDefective(Condition);

    /// <summary>A model with a "?" is not identified yet (e.g. <c>GTX 760 OEM?</c>).</summary>
    public bool ModelIsUncertain => Model.Contains('?');
}

/// <summary>The result of looking up a Card ID: the first matching row and how many rows matched.</summary>
public sealed record CardLookup(InventoryCard? Card, int Matches);

/// <summary>
/// The inventory tab as read: columns found by their names in the header row, cards in the rows below. Reading and
/// writing go through <see cref="ISheetsApi"/>; this class only interprets the cells.
/// </summary>
public sealed class InventorySheet
{
    private static readonly string[] StepIds = ["gpuz", "furmark", "occt", "heaven"];

    private readonly InventoryConfig _config;
    private readonly IReadOnlyList<IReadOnlyList<string>> _rows;
    private readonly Dictionary<string, int> _columns = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="rows">The tab's rows from row 1, as text (checkboxes read as TRUE / FALSE).</param>
    public InventorySheet(InventoryConfig config, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        _config = config;
        _rows = rows;

        var headerIndex = config.HeaderRow - 1;
        if (headerIndex >= rows.Count)
            throw new InventoryException($"The '{config.SheetName}' tab has no header row {config.HeaderRow}.");

        var header = rows[headerIndex];
        for (var i = 0; i < header.Count; i++)
        {
            var name = header[i].Trim();
            if (name.Length > 0)
                _columns.TryAdd(name, i);
        }

        var missing = config.Columns.All().Select(c => c.Name).Where(n => !_columns.ContainsKey(n.Trim())).ToList();
        if (missing.Count > 0)
        {
            throw new InventoryException(
                $"The '{config.SheetName}' tab has no column named {string.Join(", ", missing.Select(m => $"\"{m}\""))} in row {config.HeaderRow}.");
        }
    }

    /// <summary>The first row whose Card ID matches (ignoring case and surrounding spaces), and how many match.</summary>
    public CardLookup Find(string cardId)
    {
        var wanted = cardId.Trim();
        InventoryCard? first = null;
        var matches = 0;
        for (var r = _config.HeaderRow; r < _rows.Count; r++)
        {
            if (!Cell(r, _config.Columns.CardId).Equals(wanted, StringComparison.OrdinalIgnoreCase))
                continue;
            matches++;
            first ??= ReadCard(r);
        }

        return new CardLookup(first, matches);
    }

    /// <summary>
    /// Every card for the Card ID suggestions, in sheet order: rows without a Card ID are skipped, and an ID on several
    /// rows is listed once (its first row, the one Load uses).
    /// </summary>
    public IReadOnlyList<CardSummary> ListCards()
    {
        var columns = _config.Columns;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cards = new List<CardSummary>();
        for (var r = _config.HeaderRow; r < _rows.Count; r++)
        {
            var id = Cell(r, columns.CardId);
            if (id.Length > 0 && seen.Add(id))
                cards.Add(new CardSummary(id, Cell(r, columns.Model), Cell(r, columns.Condition)));
        }

        return cards;
    }

    /// <summary>The cells to write for a card's results, in the card's row.</summary>
    public IReadOnlyList<CellUpdate> BuildUpdates(int rowNumber, InventoryResults results)
    {
        var columns = _config.Columns;
        var updates = new List<CellUpdate>();
        foreach (var (stepId, ticked) in results.Steps)
        {
            if (columns.ForStep(stepId) is { } column)
                updates.Add(new CellUpdate(Range(column, rowNumber), ticked));
        }

        updates.Add(new CellUpdate(Range(columns.Cleaned, rowNumber), results.Cleaned));
        if (results.Stable is { } stable)
        {
            updates.Add(new CellUpdate(Range(columns.Stable, rowNumber), stable));
            updates.Add(new CellUpdate(Range(columns.Condition, rowNumber), results.Condition!));
        }

        return updates;
    }

    /// <summary>An A1 range for the whole tab, e.g. <c>'MAIN LIST'</c>.</summary>
    public static string TabRange(string sheetName) => $"'{sheetName.Replace("'", "''")}'";

    /// <summary>The column letters for a 0-based index: 0 → A, 25 → Z, 26 → AA.</summary>
    public static string ColumnLetters(int index)
    {
        var letters = new StringBuilder();
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
            letters.Insert(0, (char)('A' + (n - 1) % 26));
        return letters.ToString();
    }

    /// <summary>"TRUE" (any case) or "1" read as ticked; blank and anything else as unticked.</summary>
    public static bool IsTicked(string cell) =>
        cell.Trim().Equals("TRUE", StringComparison.OrdinalIgnoreCase) || cell.Trim() == "1";

    /// <summary>The card's Cooler Condition cell, e.g. <c>'MAIN LIST'!L57</c>.</summary>
    public string CoolerCell(int rowNumber) => Range(_config.Columns.Cooler, rowNumber);

    private string Range(string column, int rowNumber) =>
        $"{TabRange(_config.SheetName)}!{ColumnLetters(_columns[column.Trim()])}{rowNumber}";

    private InventoryCard ReadCard(int r)
    {
        var columns = _config.Columns;
        var steps = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in StepIds)
            steps[id] = IsTicked(Cell(r, columns.ForStep(id)!));

        return new InventoryCard(
            CardId: Cell(r, columns.CardId),
            RowNumber: r + 1,
            Manufacturer: Cell(r, columns.Manufacturer),
            Model: Cell(r, columns.Model),
            Variant: Cell(r, columns.Variant),
            Condition: Cell(r, columns.Condition),
            Cooler: Cell(r, columns.Cooler),
            Steps: steps);
    }

    /// <summary>A cell's text; rows end at their last filled cell, so cells past it are blank.</summary>
    private string Cell(int rowIndex, string column)
    {
        var row = _rows[rowIndex];
        var i = _columns[column.Trim()];
        return i < row.Count ? row[i].Trim() : string.Empty;
    }
}
