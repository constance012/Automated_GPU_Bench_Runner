using GpuBenchRunner.Core.Inventory;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Sounds;

namespace GpuBenchRunner.App;

/// <summary>
/// The loaded card's Cooler Condition (v1.3.1): a drop-down next to its Overall Condition, offering exactly the choices
/// the sheet's own drop-down allows on that cell (read at Load), and writing a change to the sheet at once, with the
/// sheet chime. Picking or leaving Passive also applies FurMark's passive-card rule.
/// </summary>
internal sealed partial class MainForm
{
    private readonly ComboBox _cooler = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Enabled = false, Margin = new Padding(3, 3, 3, 3) };
    private readonly Label _coolerLabel = new() { Text = "Cooler", AutoSize = true, Margin = new Padding(8, 7, 2, 0) };
    private bool _fillingCooler;
    private bool _coolerBusy;

    private void WireCooler()
    {
        _toolTip.SetToolTip(_cooler, "The card's Cooler Condition in the sheet; a change is written to the sheet at once");
        _cooler.SelectedIndexChanged += async (_, _) =>
        {
            if (!_fillingCooler && _cooler.SelectedItem is string value)
                await WriteCoolerAsync(value);
        };
    }

    /// <summary>After a card is loaded: its cell's choices from the sheet, with its current value selected.</summary>
    private async Task LoadCoolerChoicesAsync(InventoryCard card)
    {
        ShowCooler([], null);
        if (_inventory is not { } inventory)
            return;

        try
        {
            var choices = await inventory.CoolerChoicesAsync(card.CardId, _appClosing.Token);
            if (_loadedCard?.CardId != card.CardId)
                return; // another card was loaded meanwhile
            if (choices.Count == 0)
                _console.Write(ConsoleLevel.Info, "sheet", "The card's Cooler Condition cell has no drop-down in the sheet, so it can't be changed from here.");
            ShowCooler(choices, card.Cooler);
        }
        catch (InventoryException ex)
        {
            _console.Write(ConsoleLevel.Warning, "sheet", $"Could not read the Cooler Condition choices: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
    }

    private void ShowCooler(IReadOnlyList<string> choices, string? current)
    {
        _fillingCooler = true;
        try
        {
            _cooler.Items.Clear();
            _cooler.Items.AddRange([.. choices]);
            if (!string.IsNullOrWhiteSpace(current) && !choices.Contains(current, StringComparer.Ordinal))
                _cooler.Items.Add(current); // a value the sheet's list no longer has: shown as it is
            _cooler.SelectedItem = current is null ? null : _cooler.Items.Cast<string>().FirstOrDefault(c => c == current);
        }
        finally
        {
            _fillingCooler = false;
        }

        UpdateCoolerEnabled();
    }

    private void UpdateCoolerEnabled() =>
        _cooler.Enabled = _runner is null && !_coolerBusy && _loadedCard is not null && _cooler.Items.Count > 0;

    private async Task WriteCoolerAsync(string value)
    {
        if (_loadedCard is not { } card || _inventory is not { } inventory || value == card.Cooler)
            return;

        _coolerBusy = true;
        UpdateCoolerEnabled();
        try
        {
            var row = await inventory.WriteCoolerAsync(card.CardId, value, _appClosing.Token);
            var wasPassive = card.IsPassive;
            _loadedCard = card with { Cooler = value };
            _console.Write(ConsoleLevel.Success, "sheet", $"Cooler Condition of {card.CardId} (row {row}) set to {value}.");
            _alerts.Play(AlertSound.SheetWritten);
            if (_loadedCard.IsPassive && !wasPassive)
                UntickFurMarkForPassiveCard();
        }
        catch (InventoryException ex)
        {
            _console.Write(ConsoleLevel.Error, "sheet", $"Could not write the Cooler Condition: {ex.Message}");
            ShowCooler(_cooler.Items.Cast<string>().ToList(), card.Cooler); // back to what the sheet holds
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
        finally
        {
            _coolerBusy = false;
            UpdateCoolerEnabled();
        }
    }
}
