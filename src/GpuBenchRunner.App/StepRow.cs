using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.App;

/// <summary>
/// One step in the form: checkbox, executable path with Browse, output folder with Browse, the target subfolder
/// preview and the step's state. Steps not built yet (OCCT, Heaven before M2) are shown disabled.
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
        Target = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
        State = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Text = implemented ? string.Empty : notReadyNote ?? string.Empty };
    }

    public StepConfig Config { get; }

    public bool Implemented { get; }

    public CheckBox Check { get; }

    public TextBox ExePath { get; }

    public Button BrowseExe { get; }

    public TextBox Folder { get; }

    public Button BrowseFolder { get; }

    public Label Target { get; }

    public Label State { get; }

    public bool IsChecked => Implemented && Check.Checked;

    public void SetState(StepState state)
    {
        (State.Text, State.ForeColor) = state switch
        {
            StepState.Running => ("Running…", Color.RoyalBlue),
            StepState.Passed => ("Passed", Color.ForestGreen),
            StepState.Failed => ("Failed", Color.Firebrick),
            StepState.Skipped => ("Skipped", Color.DarkGoldenrod),
            _ => (string.Empty, SystemColors.ControlText),
        };
    }

    /// <summary>Adds the row's controls to a 7-column table at <paramref name="rowIndex"/>.</summary>
    public void AddTo(TableLayoutPanel table, int rowIndex)
    {
        table.Controls.Add(Check, 0, rowIndex);
        table.Controls.Add(ExePath, 1, rowIndex);
        table.Controls.Add(BrowseExe, 2, rowIndex);
        table.Controls.Add(Folder, 3, rowIndex);
        table.Controls.Add(BrowseFolder, 4, rowIndex);
        table.Controls.Add(Target, 5, rowIndex);
        table.Controls.Add(State, 6, rowIndex);
    }
}
