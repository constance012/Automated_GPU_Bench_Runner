using GpuBenchRunner.Core.Afterburner;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.App;

/// <summary>
/// The MSI Afterburner row: after every GPU-Z detection, Afterburner's GPU graphs get each GPU's model and memory type
/// as group names and move to the top of its on-screen display (<see cref="AfterburnerService"/>). Tied to no step,
/// since any benchmark may capture the OSD. A missing or stuck Afterburner is a console warning, never a job failure.
/// </summary>
internal sealed partial class MainForm
{
    private readonly CheckBox _afterburnerEnabled = new()
    {
        Text = "Label the OSD with this GPU",
        AutoSize = true,
        Margin = new Padding(0, 6, 8, 0),
    };

    private readonly TextBox _afterburnerPath = new() { Dock = DockStyle.Fill };
    private readonly Button _afterburnerBrowse = new() { Text = "Browse…", AutoSize = true };
    private readonly Button _afterburnerOpen = new() { Text = "Open", AutoSize = true, Margin = new Padding(0, 3, 6, 3) };
    private readonly Button _afterburnerRelabel = new() { Text = "Relabel", AutoSize = true, Margin = new Padding(0, 3, 6, 3) };
    private readonly Label _afterburnerStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };

    /// <summary>The GPUs of the last GPU-Z detection, in Afterburner's GPU1, GPU2 order; empty until then.</summary>
    private IReadOnlyList<AfterburnerGpu> _afterburnerGpus = [];

    private string _afterburnerShownPath = string.Empty;
    private bool _afterburnerBusy;
    private bool _afterburnerAgain;

    private void AddAfterburnerRow(TableLayoutPanel table, int rowIndex)
    {
        table.Controls.Add(new Label { Text = "MSI Afterburner", AutoSize = true, Anchor = AnchorStyles.Left }, 0, rowIndex);
        table.Controls.Add(_afterburnerPath, 1, rowIndex);
        table.Controls.Add(_afterburnerBrowse, 2, rowIndex);
        var tail = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        _afterburnerStatus.Margin = new Padding(3, 8, 0, 0);
        tail.Controls.AddRange([_afterburnerOpen, _afterburnerRelabel, _afterburnerEnabled, _afterburnerStatus]);
        table.Controls.Add(tail, 3, rowIndex);
        table.SetColumnSpan(tail, 6);

        _afterburnerEnabled.Checked = _config.Afterburner.Enabled;
        ShowAfterburnerPath();
    }

    private void WireAfterburner()
    {
        _afterburnerEnabled.CheckedChanged += (_, _) =>
        {
            var on = _afterburnerEnabled.Checked;
            _config.Afterburner.Enabled = on;
            SaveLocal($"Afterburner labels {(on ? "on" : "off")}.",
                () => ConfigLoader.SetLocalValue(_userDir, ["afterburner", "enabled"], on));
            if (on)
                _ = LabelAfterburnerAsync();
            else
                ShowAfterburner("Off: Afterburner's graphs are left as they are.", SystemColors.GrayText);
        };
        _afterburnerPath.Leave += (_, _) => SaveAfterburnerPath();
        _afterburnerBrowse.Click += (_, _) => BrowseExe(_afterburnerPath, "Choose MSIAfterburner.exe", SaveAfterburnerPath);
        _afterburnerPath.TextChanged += (_, _) => UpdateAfterburnerOpen();
        _afterburnerOpen.Click += async (_, _) => await OpenAfterburnerAsync();
        _afterburnerRelabel.Click += async (_, _) => await RelabelAfterburnerAsync();
        _toolTip.SetToolTip(_afterburnerOpen, "Start MSI Afterburner, or bring its window up if it is running");
        _toolTip.SetToolTip(_afterburnerRelabel,
            "Name Afterburner's GPU graphs after the Model box (e.g. loaded from the sheet) instead of GPU-Z's name, " +
            "when GPU-Z only knows the series (\"HD 6800 Series\"). The memory graphs keep GPU-Z's memory type.");
        UpdateAfterburnerOpen();
        _toolTip.SetToolTip(_afterburnerEnabled,
            "After every GPU-Z detection, name Afterburner's GPU and memory graphs after this card (\"GTX 1080 Ti\", " +
            "\"GDDR5X\") and put them at the top of the OSD. Afterburner restarts when that changes anything.");
        _toolTip.SetToolTip(_afterburnerPath, "MSIAfterburner.exe; found by itself when Afterburner runs or is in the default folder");
    }

    /// <summary>Fills the path box with the set path, or the Afterburner found running or in the default folder.</summary>
    private void ShowAfterburnerPath()
    {
        var found = AfterburnerService().FindExePath();
        _afterburnerShownPath = _config.Afterburner.ExePath.Length > 0 ? _config.Afterburner.ExePath : found ?? string.Empty;
        _afterburnerPath.Text = _afterburnerShownPath;
        if (!_config.Afterburner.Enabled)
            ShowAfterburner("Off: Afterburner's graphs are left as they are.", SystemColors.GrayText);
        else if (found is null)
            ShowAfterburner("MSI Afterburner not found: its OSD is not labelled.", Color.Firebrick);
        else
            ShowAfterburner("Waiting for GPU-Z to detect the card.", SystemColors.GrayText);
    }

    private void SaveAfterburnerPath()
    {
        var path = _afterburnerPath.Text.Trim();
        if (path == _afterburnerShownPath)
            return;
        _afterburnerShownPath = path;
        _config.Afterburner.ExePath = path;
        SaveLocal("MSI Afterburner path saved.", () => ConfigLoader.SetLocalValue(_userDir, ["afterburner", "exePath"], path));
        _ = LabelAfterburnerAsync();
    }

    private AfterburnerService AfterburnerService() => new(_config.Afterburner.ExePath, _userDir);

    /// <summary>
    /// Greyed out without a path, while a job runs (Afterburner's window would cover the benchmark being captured) and
    /// while the graphs are being relabelled (Afterburner is closed and started again then).
    /// </summary>
    private void UpdateAfterburnerOpen() =>
        _afterburnerOpen.Enabled = _afterburnerRelabel.Enabled =
            _runner is null && !_afterburnerBusy && _afterburnerPath.Text.Trim().Length > 0;

    /// <summary>
    /// The Relabel button: labels the graphs now with the Model box's model (GPU-Z may only name the series of an old
    /// AMD card, "HD 6800 Series" or "R9 200 Series"), whether the checkbox is ticked or not. The GPU count and memory
    /// types still come from GPU-Z's detection.
    /// </summary>
    private async Task RelabelAfterburnerAsync()
    {
        SaveAfterburnerPath(); // a path typed but not yet saved (the box may still have focus)
        var model = _model.Text.Trim();
        if (model.Length == 0)
        {
            _console.Write(ConsoleLevel.Warning, "afterburner", "Type or load the card's model first: Relabel names the graphs after the Model box.");
            return;
        }

        if (_afterburnerGpus.Count == 0)
        {
            _console.Write(ConsoleLevel.Warning, "afterburner",
                "Detect the card with GPU-Z first: Relabel needs its GPU count and memory type.");
            return;
        }

        _console.Write(ConsoleLevel.Info, "afterburner", $"Relabelling Afterburner's graphs as {model}.");
        await LabelAfterburnerAsync(model);
    }

    /// <summary>The Open button: starts Afterburner, or brings its window up when it runs in the tray.</summary>
    private async Task OpenAfterburnerAsync()
    {
        SaveAfterburnerPath(); // a path typed but not yet saved (the box may still have focus)
        if (_afterburnerBusy)
            return; // a new path relabels the graphs, which starts Afterburner anyway

        if (AfterburnerService().FindExePath() is not { } exe)
        {
            _console.Write(ConsoleLevel.Warning, "afterburner", "MSI Afterburner was not found: set its path on the MSI Afterburner row.");
            return;
        }

        _afterburnerOpen.Enabled = false;
        try
        {
            await new AfterburnerProcess().OpenAsync(exe, _appClosing.Token);
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            _console.Write(ConsoleLevel.Warning, "afterburner", $"Could not open MSI Afterburner: {ex.Message}");
        }
        finally
        {
            UpdateAfterburnerOpen();
        }
    }

    /// <summary>
    /// Labels Afterburner's graphs with the last detection's GPUs, when the checkbox is ticked, or with
    /// <paramref name="model"/> (the Relabel button) whether it is ticked or not. One run at a time; a request during a
    /// run starts another one afterwards, with the settings as they are then (and GPU-Z's model).
    /// </summary>
    private async Task LabelAfterburnerAsync(string? model = null)
    {
        if ((model is null && !_config.Afterburner.Enabled) || _afterburnerGpus.Count == 0 || _runner is not null)
            return;
        if (_afterburnerBusy)
        {
            _afterburnerAgain = true;
            return;
        }

        _afterburnerBusy = true;
        UpdateAfterburnerOpen();
        try
        {
            do
            {
                _afterburnerAgain = false;
                var gpus = model is null ? _afterburnerGpus : AfterburnerGpu.WithModel(_afterburnerGpus, model);
                model = null; // a run asked for meanwhile is an automatic one
                var service = AfterburnerService();
                ShowAfterburner("Labelling Afterburner's graphs…", SystemColors.GrayText);
                var result = await Task.Run(() => service.LabelAsync(gpus, AfterburnerProgress, _appClosing.Token));
                ReportAfterburner(result, gpus);
            }
            while (_afterburnerAgain && _config.Afterburner.Enabled && _runner is null);
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
        finally
        {
            _afterburnerBusy = false;
            UpdateAfterburnerOpen();
        }
    }

    private void AfterburnerProgress(string message)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        BeginInvoke(() => _console.Write(ConsoleLevel.Info, "afterburner", message));
    }

    private void ReportAfterburner(AfterburnerResult result, IReadOnlyList<AfterburnerGpu> gpus)
    {
        _console.Write(result.Outcome switch
        {
            AfterburnerOutcome.Labelled => ConsoleLevel.Success,
            AfterburnerOutcome.UpToDate => ConsoleLevel.Info,
            _ => ConsoleLevel.Warning,
        }, "afterburner", result.Message);

        if (result.Skipped is { Count: > 0 } skipped)
            _console.Write(ConsoleLevel.Info, "afterburner",
                $"Not labelled (Afterburner doesn't list them or has never shown them in its OSD): {string.Join(", ", skipped)}.");

        if (result.Added is { Count: > 0 } added)
            _console.Write(ConsoleLevel.Info, "afterburner",
                $"Added to Afterburner's graph list, which was still named for another GPU count: {string.Join(", ", added)}.");

        if (result.Ticked is { Count: > 0 } ticked)
            _console.Write(ConsoleLevel.Info, "afterburner",
                $"Ticked in Afterburner's graph list (they were unticked): {string.Join(", ", ticked)}. A graph stays empty if this card has no sensor for it.");

        if (result.ExePath is { } exe && _config.Afterburner.ExePath.Length == 0 && _afterburnerPath.Text.Trim().Length == 0)
            _afterburnerPath.Text = _afterburnerShownPath = exe;

        var described = Core.Afterburner.AfterburnerService.Describe(gpus);
        switch (result.Outcome)
        {
            case AfterburnerOutcome.Labelled:
            case AfterburnerOutcome.UpToDate:
                ShowAfterburner($"OSD labelled: {described}", Color.ForestGreen, result.Message);
                break;
            case AfterburnerOutcome.NotFound:
                ShowAfterburner("MSI Afterburner not found: its OSD is not labelled.", Color.Firebrick, result.Message);
                break;
            default:
                ShowAfterburner("OSD not labelled: see the console.", Color.Firebrick, result.Message);
                break;
        }
    }

    private void ShowAfterburner(string text, Color color, string? tooltip = null)
    {
        _afterburnerStatus.Text = text;
        _afterburnerStatus.ForeColor = color;
        _toolTip.SetToolTip(_afterburnerStatus, tooltip ?? text);
    }
}
