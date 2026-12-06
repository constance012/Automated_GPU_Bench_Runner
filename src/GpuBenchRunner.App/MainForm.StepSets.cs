using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.App;

/// <summary>
/// Remembered steps and step sets (v1.3.1): ticking a step saves it (each step's <c>enabled</c> in
/// config.local.json), so the ticks come back at the next start; the Step set drop-down ticks a set's steps (six
/// ready-made ones, then the operator's own from <c>step-sets.json</c>) and shows "Custom" when the ticks match none.
/// </summary>
internal sealed partial class MainForm
{
    private const string CustomSet = "Custom";

    private readonly ComboBox _stepSet = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly Button _saveStepSet = new() { Text = "Save set…", AutoSize = true };
    private readonly Button _deleteStepSet = new() { Text = "Delete", AutoSize = true };
    private List<StepSet> _ownSets = [];
    private bool _applyingSet;

    /// <summary>Set while a tick changes for one card only (a passive card's FurMark), which is not remembered.</summary>
    private bool _notRemembering;

    /// <summary>The Step set line above the step rows.</summary>
    private Control BuildStepSetLine()
    {
        try
        {
            _ownSets = StepSets.LoadOwn(_userDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _console.Write(ConsoleLevel.Error, "app", $"Could not read {StepSets.FileName}: {ex.Message}");
        }

        _toolTip.SetToolTip(_stepSet, "Tick a set of steps; ticking steps by hand afterwards is fine (the set then reads Custom)");
        _toolTip.SetToolTip(_saveStepSet, "Save the ticked steps as a set of your own");
        _toolTip.SetToolTip(_deleteStepSet, "Delete the chosen set (only your own sets can be deleted)");

        var line = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
        line.Controls.AddRange(
        [
            new Label { Text = "Step set", AutoSize = true, Margin = new Padding(3, 7, 4, 0) },
            _stepSet, _saveStepSet, _deleteStepSet,
        ]);
        return line;
    }

    /// <summary>After the rows exist: fill the drop-down and wire it.</summary>
    private void WireStepSets()
    {
        FillStepSets();
        _stepSet.SelectedIndexChanged += (_, _) =>
        {
            if (_applyingSet || _stepSet.SelectedItem is not string name || name == CustomSet)
                return;
            if (StepSets.All(_ownSets).FirstOrDefault(s => s.Name == name) is { } set)
                ApplyStepSet(set);
            _deleteStepSet.Enabled = !StepSets.IsBuiltIn(name);
        };
        _saveStepSet.Click += (_, _) => SaveStepSet();
        _deleteStepSet.Click += (_, _) => DeleteStepSet();
    }

    private void FillStepSets()
    {
        _applyingSet = true;
        try
        {
            _stepSet.Items.Clear();
            foreach (var set in StepSets.All(_ownSets))
                _stepSet.Items.Add(set.Name);
            _stepSet.Items.Add(CustomSet);
        }
        finally
        {
            _applyingSet = false;
        }

        ShowMatchingSet();
    }

    /// <summary>Selects the set the ticks match, or Custom, without ticking anything.</summary>
    private void ShowMatchingSet()
    {
        if (_applyingSet)
            return;
        var name = StepSets.Matching(StepSets.All(_ownSets), CheckedStepIds())?.Name ?? CustomSet;
        _applyingSet = true;
        try
        {
            _stepSet.SelectedItem = name;
        }
        finally
        {
            _applyingSet = false;
        }

        _deleteStepSet.Enabled = name != CustomSet && !StepSets.IsBuiltIn(name) && _runner is null;
    }

    private void ApplyStepSet(StepSet set)
    {
        _applyingSet = true;
        try
        {
            foreach (var row in _rows.Where(r => r.Implemented))
                row.Check.Checked = set.Steps.Contains(row.Config.Id, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _applyingSet = false;
        }

        _console.Write(ConsoleLevel.Info, "app", $"Step set {set.Name}: {DescribeTicked()}.");
    }

    /// <summary>Saves a step's tick (its <c>enabled</c>) so it comes back at the next start.</summary>
    private void RememberTick(StepRow row)
    {
        var on = row.Check.Checked;
        if (_notRemembering || row.Config.Enabled == on)
            return;
        row.Config.Enabled = on;
        var id = row.Config.Id;
        ConfigLoaderSilently(() => ConfigLoader.SetLocalStepValue(_userDir, id, "enabled", on));
    }

    private void SaveStepSet()
    {
        var name = Prompt.Ask(this, "Save step set", "Name for the ticked steps, e.g. \"Quick + FurMark\":",
            _stepSet.SelectedItem is string current && current != CustomSet && !StepSets.IsBuiltIn(current) ? current : string.Empty);
        if (string.IsNullOrWhiteSpace(name))
            return;

        try
        {
            _ownSets = StepSets.WithOwn(_ownSets, new StepSet(name, CheckedStepIds()));
            StepSets.SaveOwn(_userDir, _ownSets);
            _console.Write(ConsoleLevel.Success, "app", $"Saved step set {name.Trim()}: {DescribeTicked()}.");
        }
        catch (ArgumentException ex)
        {
            _console.Write(ConsoleLevel.Warning, "app", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _console.Write(ConsoleLevel.Error, "app", $"Could not save {StepSets.FileName}: {ex.Message}");
        }

        FillStepSets();
    }

    private void DeleteStepSet()
    {
        if (_stepSet.SelectedItem is not string name || name == CustomSet || StepSets.IsBuiltIn(name))
            return;
        if (MessageBox.Show(this, $"Delete the step set {name}?", "GpuBenchRunner", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        _ownSets = _ownSets.Where(s => !s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        try
        {
            StepSets.SaveOwn(_userDir, _ownSets);
            _console.Write(ConsoleLevel.Info, "app", $"Deleted step set {name}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _console.Write(ConsoleLevel.Error, "app", $"Could not save {StepSets.FileName}: {ex.Message}");
        }

        FillStepSets();
    }

    private string DescribeTicked()
    {
        var names = _rows.Where(r => r.IsChecked).Select(r => r.Config.DisplayName).ToList();
        return names.Count == 0 ? "no step" : string.Join(", ", names);
    }

    /// <summary>A one-line text prompt.</summary>
    private static class Prompt
    {
        public static string? Ask(IWin32Window owner, string title, string text, string value)
        {
            using var form = new Form
            {
                Text = title,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12),
            };
            var label = new Label { Text = text, AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
            var box = new TextBox { Text = value, Width = 260 };
            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange([cancel, ok]);
            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
            layout.Controls.Add(label);
            layout.Controls.Add(box);
            layout.Controls.Add(buttons);
            form.Controls.Add(layout);
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            return form.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
        }
    }
}
