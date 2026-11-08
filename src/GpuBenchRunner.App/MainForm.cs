using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.App;

/// <summary>
/// Placeholder shell for milestone M0: loads the config and lists the steps.
/// The job form, step runner, countdown and Cancel arrive in M1.
/// </summary>
internal sealed class MainForm : Form
{
    private readonly TextBox _log;

    public MainForm()
    {
        Text = "GpuBenchRunner";
        Width = 800;
        Height = 500;
        StartPosition = FormStartPosition.CenterScreen;

        _log = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font(FontFamily.GenericMonospace, 9f),
        };
        Controls.Add(_log);

        Load += (_, _) => ShowConfig();
    }

    private void ShowConfig()
    {
        try
        {
            var (config, path) = ConfigLoader.Load();
            Append($"Config: {path}");
            foreach (var step in config.Steps)
                Append($"  [{(step.Enabled ? 'x' : ' ')}] {step.DisplayName,-16} -> {step.LocalFolder}");

            var errors = config.Validate();
            Append(errors.Count == 0 ? "Config OK." : "Config problems:");
            foreach (var error in errors)
                Append("  - " + error);

            Append("");
            Append("Step execution is not implemented yet (milestone M1: GPU-Z and FurMark 2).");
        }
        catch (Exception ex)
        {
            Append("Could not load config: " + ex.Message);
        }
    }

    private void Append(string line) => _log.AppendText(line + Environment.NewLine);
}
