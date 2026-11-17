using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.App;

/// <summary>
/// One step in the form: checkbox, executable path with Browse, output folder with Browse and Open, the target subfolder
/// preview, the step's state, and its checkbox in the inventory sheet (Passed, read-only). Steps not built yet are
/// shown disabled.
/// </summary>
internal sealed class StepRow
{
    public StepRow(StepConfig config, bool implemented, string? notReadyNote)
    {
        Config = config;
        Implemented = implemented;

        Check = new CheckBox
        {
            Text = config.DisplayName,
            Checked = implemented && config.Enabled,
            Enabled = implemented,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
        };
        ExePath = new TextBox { Text = config.ExePath, Dock = DockStyle.Fill, Enabled = implemented };
        BrowseExe = new Button { Text = "Browse…", AutoSize = true, Enabled = implemented };
        Folder = new TextBox { Text = config.LocalFolder, Dock = DockStyle.Fill, Enabled = implemented };
        BrowseFolder = new Button { Text = "Browse…", AutoSize = true, Enabled = implemented };
        OpenFolder = new Button { Text = "Open", AutoSize = true, Enabled = implemented };
        // Fixed-size labels: an auto-sized label grows with the card name as you type and makes the whole table
        // (and the path fields) widen. Long text is cut with "…" and shown in full as a tooltip.
        Target = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = SystemColors.GrayText,
            Width = 260,
        };
        State = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Width = 110,
            Text = implemented ? string.Empty : notReadyNote ?? string.Empty,
        };
        // Read-only: it shows the sheet, and changes only when a job's results are written there.
        Passed = new CheckBox { AutoCheck = false, AutoSize = true, Anchor = AnchorStyles.None, Enabled = false, Margin = new Padding(3, 6, 3, 3) };
    }

    public StepConfig Config { get; }

    public bool Implemented { get; }

    public CheckBox Check { get; }

    public TextBox ExePath { get; }

    public Button BrowseExe { get; }

    public TextBox Folder { get; }

    public Button BrowseFolder { get; }

    /// <summary>Opens the output folder (the card's subfolder when it exists) in Explorer.</summary>
    public Button OpenFolder { get; }

    public Label Target { get; }

    public Label State { get; }

    /// <summary>The step's checkbox in the inventory sheet (POST?, Stress Test?, ...) for the loaded card. Read-only.</summary>
    public CheckBox Passed { get; }

    public bool IsChecked => Implemented && Check.Checked;

    /// <summary>The step's options line under its row (FurMark's VSync), if any.</summary>
    public Control? Options { get; set; }

    /// <summary>
    /// Greys out everything that belongs to the step unless it is ticked, so the ticked steps stand out. While a job
    /// runs, the whole row is locked, checkbox included.
    /// </summary>
    public void UpdateEnabled(bool jobRunning)
    {
        Check.Enabled = Implemented && !jobRunning;
        var editable = IsChecked && !jobRunning;
        ExePath.Enabled = BrowseExe.Enabled = Folder.Enabled = BrowseFolder.Enabled = editable;
        // Looking at the screenshots is always fine, even for an unticked step or while a job runs.
        OpenFolder.Enabled = Implemented;
        Target.Enabled = IsChecked;
        if (Options is not null)
            Options.Enabled = editable;
    }

    /// <summary>Sets the "saves into" text; the full path also shows as a tooltip when it is cut off.</summary>
    public void SetTarget(string text, ToolTip toolTip)
    {
        Target.Text = text;
        toolTip.SetToolTip(Target, text);
    }

    public void SetState(StepState state)
    {
        (State.Text, State.ForeColor) = state switch
        {
            StepState.Running => ("Running…", Color.RoyalBlue),
            StepState.Passed => ("Passed", Color.ForestGreen),
            StepState.Failed => ("Failed", Color.Firebrick),
            StepState.Skipped => ("Skipped", Color.DarkGoldenrod),
            StepState.FailedCheck => ("Saved, failed", Color.Firebrick),
            _ => (string.Empty, SystemColors.ControlText),
        };
    }

    /// <summary>Shows the sheet's checkbox for the loaded card; null (no card loaded) shows it empty and greyed out.</summary>
    public void SetPassed(bool? ticked)
    {
        Passed.Checked = ticked == true;
        Passed.Enabled = ticked is not null;
    }

    /// <summary>Adds the row's controls to a 9-column table at <paramref name="rowIndex"/>.</summary>
    public void AddTo(TableLayoutPanel table, int rowIndex)
    {
        table.Controls.Add(Check, 0, rowIndex);
        table.Controls.Add(ExePath, 1, rowIndex);
        table.Controls.Add(BrowseExe, 2, rowIndex);
        table.Controls.Add(Folder, 3, rowIndex);
        table.Controls.Add(BrowseFolder, 4, rowIndex);
        table.Controls.Add(OpenFolder, 5, rowIndex);
        table.Controls.Add(Target, 6, rowIndex);
        table.Controls.Add(State, 7, rowIndex);
        table.Controls.Add(Passed, 8, rowIndex);
    }
}
