using GpuBenchRunner.App.Hardware;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.GpuZ;
using GpuBenchRunner.Core.Heaven;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Monitoring;
using GpuBenchRunner.Core.Naming;
using GpuBenchRunner.Core.Steps;
using GpuBenchRunner.Upload;

namespace GpuBenchRunner.App;

/// <summary>
/// The job form: card fields with autofill, one row per step (executable and output folder pickers), live GPU
/// temperature, a read-only console, a countdown, and Start / Cancel.
/// </summary>
internal sealed class MainForm : Form
{
    private static readonly string[] ImplementedSteps = ["gpuz", "furmark", "occt", "heaven"];

    private readonly string _userDir = AppPaths.UserDataDir;
    private readonly ConsoleView _console = new() { Dock = DockStyle.Fill };
    private readonly Progress<JobEvent> _events;
    private readonly CancellationTokenSource _appClosing = new();

    private readonly ComboBox _brand = CardField();
    private readonly ComboBox _model = CardField();
    private readonly ComboBox _variant = CardField();
    private readonly ComboBox _suffix = CardField();
    private readonly Button _detect = new() { Text = "Detect with GPU-Z", AutoSize = true };
    private readonly Label _detected = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
    private readonly Label _temperature = new() { AutoSize = true, Font = new Font("Segoe UI", 16f, FontStyle.Bold), Text = "GPU — °C" };
    private readonly Label _temperatureNote = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Text = "Reading temperature…" };
    private readonly TextBox _teraBoxPath = new() { Dock = DockStyle.Fill };
    private readonly Label _teraBoxStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText, Text = "Checking TeraBox…" };
    private readonly System.Windows.Forms.Timer _teraBoxTimer = new() { Interval = 15_000 };
    private bool _teraBoxStarting;
    private bool? _teraBoxWasRunning;
    private readonly Button _teraBoxBrowse = new() { Text = "Browse…", AutoSize = true };
    private readonly Button _teraBoxOpen = new() { Text = "Open", AutoSize = true, Margin = new Padding(0, 3, 6, 3) };
    private readonly Label _countdown = new() { AutoSize = true, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Anchor = AnchorStyles.Left };
    private readonly Label _problems = new() { AutoSize = true, ForeColor = Color.Firebrick, Anchor = AnchorStyles.Left };
    private readonly Button _start = new() { Text = "Start", Width = 110, Height = 34, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
    private readonly Button _cancel = new() { Text = "Cancel", Width = 110, Height = 34, Enabled = false };
    private readonly List<StepRow> _rows = [];
    private readonly ToolTip _toolTip = new();
    private readonly CheckBox _furMarkVsync = new() { Text = "FurMark VSync", AutoSize = true };

    private AppConfig _config = new();
    private FormHistory _history = new();
    private GpuZCard? _dumpCard;
    private bool _detecting;
    private string[] _integratedGpuNames = [];
    private string? _autoSuffix;
    private LibreHardwareMonitorSource? _temperatureSource;
    private TemperatureWatchdog? _watchdog;
    private JobRunner? _runner;
    private bool _closeAfterJob;

    public MainForm()
    {
        Text = $"GpuBenchRunner {AppInfo.Version}";
        Icon = LoadAppIcon();
        Width = 1330;
        Height = 860;
        // Small enough to fit a 1920x1080 screen at 150% scaling (1280x~690 usable in scaled units).
        MinimumSize = new Size(800, 520);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);

        // The text and controls follow the display scale but the window size does not, so size it here: 1330x860 at
        // 100%, scaled up on a scaled display. When that is larger than the screen (a 1080p TV at 150% needs
        // 1875x1290), open maximized instead; the console shrinks first.
        Load += (_, _) =>
        {
            var scale = DeviceDpi / 96.0;
            var area = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size((int)(800 * scale), (int)(520 * scale));
            var size = new Size((int)(1330 * scale), (int)(860 * scale));
            if (size.Width > area.Width || size.Height > area.Height)
            {
                WindowState = FormWindowState.Maximized;
            }
            else
            {
                Size = size;
                Location = new Point(area.Left + (area.Width - size.Width) / 2, area.Top + (area.Height - size.Height) / 2);
            }
        };

        _events = new Progress<JobEvent>(OnJobEvent);

        if (!LoadConfig())
        {
            Controls.Add(_console);
            return;
        }

        BuildLayout();
        WireEvents();
        RefreshTargets();

        Load += async (_, _) => await OnLoadedAsync();
        FormClosing += OnFormClosing;
    }

    /// <summary>The app icon with every size, so the title bar and taskbar pick a sharp one at any display scale.</summary>
    private static Icon? LoadAppIcon()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("GpuBenchRunner.app.ico");
        return stream is null ? null : new Icon(stream);
    }

    private static ComboBox CardField() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDown,
        AutoCompleteMode = AutoCompleteMode.SuggestAppend,
        AutoCompleteSource = AutoCompleteSource.ListItems,
        Width = 220,
    };

    // ---------------------------------------------------------------- layout

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(10) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(BuildTop(), 0, 0);
        root.Controls.Add(BuildSteps(), 0, 1);

        var consoleBox = new GroupBox { Text = "Console", Dock = DockStyle.Fill, Padding = new Padding(6) };
        consoleBox.Controls.Add(_console);
        root.Controls.Add(consoleBox, 0, 2);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        bottom.Controls.AddRange([_start, _cancel, _countdown, _problems]);
        _countdown.Margin = new Padding(16, 8, 16, 0);
        _problems.Margin = new Padding(8, 10, 0, 0);
        root.Controls.Add(bottom, 0, 3);

        Controls.Add(root);
    }

    private Control BuildTop()
    {
        var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var card = new GroupBox { Text = "Card", Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(8) };
        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4 };
        AddField(fields, 0, 0, "Brand", _brand);
        AddField(fields, 0, 2, "Model", _model);
        AddField(fields, 1, 0, "Variant", _variant);
        AddField(fields, 1, 2, "Suffix", _suffix);
        var detectRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        detectRow.Controls.AddRange([_detect, _detected]);
        _detected.Margin = new Padding(8, 8, 0, 0);
        fields.Controls.Add(detectRow, 0, 2);
        fields.SetColumnSpan(detectRow, 4);
        card.Controls.Add(fields);
        top.Controls.Add(card, 0, 0);

        var gpu = new GroupBox { Text = "GPU temperature", AutoSize = true, Padding = new Padding(10), MinimumSize = new Size(300, 0) };
        var temp = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        temp.Controls.AddRange([_temperature, _temperatureNote]);
        gpu.Controls.Add(temp);
        top.Controls.Add(gpu, 1, 0);
        return top;
    }

    private static void AddField(TableLayoutPanel table, int row, int column, string label, Control field)
    {
        table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 6, 3) }, column, row);
        table.Controls.Add(field, column + 1, row);
    }

    private Control BuildSteps()
    {
        var box = new GroupBox { Text = "Steps and tools", Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(8) };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 8 };
        // Text columns share the width by percent; the "saves into" and state columns have a fixed width so typing
        // a long card name never resizes the table.
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));

        string[] headers = ["Step", "Executable", "", "Output folder (synced)", "", "", "Saves into", "State"];
        for (var i = 0; i < headers.Length; i++)
            table.Controls.Add(new Label { Text = headers[i], AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, i, 0);

        var rowIndex = 1;
        foreach (var step in _config.Steps)
        {
            var implemented = ImplementedSteps.Contains(step.Id, StringComparer.OrdinalIgnoreCase);
            var row = new StepRow(step, implemented, "Coming in M2");
            row.AddTo(table, rowIndex++);
            _rows.Add(row);

            if (step.Id.Equals("furmark", StringComparison.OrdinalIgnoreCase))
                AddOptionsRow(table, rowIndex++, row.Options = BuildFurMarkOptions(step));
            else if (step.Id.Equals("heaven", StringComparison.OrdinalIgnoreCase))
                AddOptionsRow(table, rowIndex++, row.Options = BuildHeavenOptions(step));

            row.UpdateEnabled(jobRunning: false);
        }

        table.Controls.Add(new Label { Text = "TeraBox client", AutoSize = true, Anchor = AnchorStyles.Left }, 0, rowIndex);
        _teraBoxPath.Text = _config.TeraBox.ClientExePath;
        table.Controls.Add(_teraBoxPath, 1, rowIndex);
        table.Controls.Add(_teraBoxBrowse, 2, rowIndex);
        // The client's folder backup uploads the synced folders; the runner starts it and shows whether it runs.
        // Open sits right after Browse, followed by the client's state.
        var teraBoxTail = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        _teraBoxStatus.Margin = new Padding(3, 8, 0, 0);
        teraBoxTail.Controls.AddRange([_teraBoxOpen, _teraBoxStatus]);
        table.Controls.Add(teraBoxTail, 3, rowIndex);
        table.SetColumnSpan(teraBoxTail, 5);

        box.Controls.Add(table);
        return box;
    }

    /// <summary>
    /// A fixed-height band for a step's options. Not auto-sized, so a long options line never widens the table (and
    /// the window) the way an auto-sized panel spanning the columns would; anything too long is cut at the edge.
    /// </summary>
    private static FlowLayoutPanel OptionsPanel() => new()
    {
        AutoSize = false,
        Height = 30,
        Dock = DockStyle.Fill,
        WrapContents = false,
        Margin = new Padding(0),
    };

    /// <summary>A step's options on their own line under its row (FurMark's VSync, Heaven's settings).</summary>
    private static void AddOptionsRow(TableLayoutPanel table, int rowIndex, Control options)
    {
        table.Controls.Add(options, 1, rowIndex);
        table.SetColumnSpan(options, 7);
    }

    /// <summary>
    /// Heaven's API, Quality and Tessellation drop-downs (they differ per GPU). Each change is saved to
    /// config.local.json; Tessellation is greyed out for DirectX 9, which has none.
    /// </summary>
    private Control BuildHeavenOptions(StepConfig heaven)
    {
        var api = OptionBox(HeavenSettings.Apis, heaven.GetOption(HeavenSettings.ApiKey, HeavenSettings.DefaultApi));
        var quality = OptionBox(HeavenSettings.Qualities, heaven.GetOption(HeavenSettings.QualityKey, HeavenSettings.DefaultQuality));
        var tessellation = OptionBox(HeavenSettings.Tessellations, heaven.GetOption(HeavenSettings.TessellationKey, HeavenSettings.DefaultTessellation));

        void UpdateTessellation() => tessellation.Enabled = HeavenSettings.SupportsTessellation(api.Text);
        UpdateTessellation();
        tessellation.EnabledChanged += (_, _) =>
        {
            // Re-applies the DirectX 9 rule when the whole options line is re-enabled (step ticked, job ended).
            if (tessellation.Enabled && !HeavenSettings.SupportsTessellation(api.Text))
                tessellation.Enabled = false;
        };

        void Save(string key, ComboBox box)
        {
            heaven.Options[key] = box.Text;
            var options = new System.Text.Json.Nodes.JsonObject();
            foreach (var (k, v) in heaven.Options)
                options[k] = v;
            SaveLocal($"Heaven {key} set to {box.Text}.", () => ConfigLoader.SetLocalStepValue(_userDir, heaven.Id, "options", options));
        }

        api.SelectedIndexChanged += (_, _) => { UpdateTessellation(); Save(HeavenSettings.ApiKey, api); };
        quality.SelectedIndexChanged += (_, _) => Save(HeavenSettings.QualityKey, quality);
        tessellation.SelectedIndexChanged += (_, _) => Save(HeavenSettings.TessellationKey, tessellation);

        var panel = OptionsPanel();
        panel.Controls.AddRange(
        [
            OptionLabel("Heaven API"), api,
            OptionLabel("Quality"), quality,
            OptionLabel("Tessellation"), tessellation,
            new Label { Text = "Set per GPU. 1920x1080 windowed, no AA, stereo 3D or multi-monitor.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(12, 6, 0, 0) },
        ]);
        return panel;

        static ComboBox OptionBox(IReadOnlyList<string> values, string selected)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
            box.Items.AddRange([.. values]);
            var index = values.ToList().FindIndex(v => v.Equals(selected, StringComparison.OrdinalIgnoreCase));
            box.SelectedIndex = index >= 0 ? index : 0;
            return box;
        }

        static Label OptionLabel(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 6, 2, 0) };
    }

    private Control BuildFurMarkOptions(StepConfig furmark)
    {
        _furMarkVsync.Checked = furmark.Vsync;
        var note = new Label
        {
            Text = "Caps FurMark at the monitor's refresh rate (60 FPS on the bench). Leave off so fast GPUs reach full load.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(6, 6, 0, 0),
        };
        var panel = OptionsPanel();
        panel.Controls.AddRange([_furMarkVsync, note]);

        _furMarkVsync.CheckedChanged += (_, _) =>
        {
            furmark.Vsync = _furMarkVsync.Checked;
            var on = furmark.Vsync;
            SaveLocal($"FurMark VSync {(on ? "on" : "off")}.", () => ConfigLoader.SetLocalStepValue(_userDir, furmark.Id, "vsync", on));
        };
        return panel;
    }

    // ---------------------------------------------------------------- events

    private void WireEvents()
    {
        foreach (var field in new[] { _brand, _model, _variant, _suffix })
            field.TextChanged += (_, _) => RefreshTargets();

        foreach (var row in _rows)
        {
            row.Check.CheckedChanged += (_, _) =>
            {
                row.UpdateEnabled(_runner is not null);
                RefreshTargets();
            };
            row.ExePath.Leave += (_, _) => SaveStepSettings(row);
            row.Folder.Leave += (_, _) => SaveStepSettings(row);
            row.BrowseExe.Click += (_, _) => BrowseExe(row.ExePath, $"Choose the {row.Config.DisplayName} executable", () => SaveStepSettings(row));
            row.BrowseFolder.Click += (_, _) => BrowseFolder(row);
            row.OpenFolder.Click += (_, _) => OpenFolder(row);
            _toolTip.SetToolTip(row.OpenFolder, "Open the screenshots folder in Explorer");
        }

        _teraBoxPath.Leave += (_, _) => SaveTeraBoxPath();
        _teraBoxTimer.Tick += (_, _) => RefreshTeraBox();
        _teraBoxBrowse.Click += (_, _) => BrowseExe(_teraBoxPath, "Choose the TeraBox client executable", SaveTeraBoxPath);
        _teraBoxPath.TextChanged += (_, _) => UpdateTeraBoxOpen();
        _teraBoxOpen.Click += async (_, _) => await OpenTeraBoxAsync();
        _toolTip.SetToolTip(_teraBoxOpen, "Start TeraBox, or bring its window to the front if it is running");
        UpdateTeraBoxOpen();
        _detect.Click += async (_, _) => await DetectCardAsync(fillModel: true);
        _start.Click += async (_, _) => await StartJobAsync();
        _cancel.Click += (_, _) => _runner?.Abort("Cancelled by the operator.");
    }

    private async Task OnLoadedAsync()
    {
        _console.Write(ConsoleLevel.Info, "app", $"GpuBenchRunner {AppInfo.Version} started{(AppInfo.IsElevated ? " as administrator" : string.Empty)}.");
        if (!AppInfo.IsElevated)
            _console.Write(ConsoleLevel.Warning, "app", "Not running as administrator: GPU-Z needs admin rights and will fail.");

        StartTemperatureMonitor();
        _ = EnsureTeraBoxAsync();
        _teraBoxTimer.Start();

        if (File.Exists(_config.GetStep("gpuz")?.ExePath))
            await DetectCardAsync(fillModel: string.IsNullOrWhiteSpace(_model.Text));
        else
            _console.Write(ConsoleLevel.Warning, "app", "Choose GPU-Z's executable to detect the card.");
    }

    private void OnJobEvent(JobEvent e)
    {
        switch (e)
        {
            case ConsoleEvent line:
                _console.Write(line);
                break;
            case TimerEvent timer:
                var name = _config.GetStep(timer.StepId)?.DisplayName ?? timer.StepId;
                _countdown.Text = timer.Remaining > TimeSpan.Zero ? $"{name}: {timer.Remaining:mm\\:ss} left" : string.Empty;
                break;
            case StepStateEvent state:
                _rows.FirstOrDefault(r => r.Config.Id == state.StepId)?.SetState(state.State);
                break;
            case TemperatureEvent temperature:
                ShowTemperature(temperature);
                break;
        }
    }

    private void ShowTemperature(TemperatureEvent e)
    {
        // With several GPUs (SLI, a dual-GPU card) the tile shows the hottest and says which one it is.
        var which = e.GpuCount > 1 ? $"{e.GpuLabel}, hottest of {e.GpuCount} GPUs" : e.GpuLabel ?? "GPU";
        _temperature.Text = e.Celsius is { } c ? $"GPU {c:0} °C" : "GPU — °C";
        switch (e.Level)
        {
            case TemperatureLevel.Warning:
            case TemperatureLevel.Critical:
                _temperature.ForeColor = Color.White;
                _temperature.BackColor = Color.Firebrick;
                _temperatureNote.ForeColor = Color.Firebrick;
                _temperatureNote.Text = $"HIGH TEMPERATURE (warning above {_config.Watchdog.WarnTemperatureC} °C, abort above {_config.Watchdog.MaxTemperatureC} °C)" +
                                        (e.GpuCount > 1 ? Environment.NewLine + which : string.Empty);
                break;
            case TemperatureLevel.Normal:
                _temperature.ForeColor = Color.ForestGreen;
                _temperature.BackColor = Color.Transparent;
                _temperatureNote.ForeColor = SystemColors.GrayText;
                _temperatureNote.Text = which;
                break;
            default:
                _temperature.ForeColor = SystemColors.GrayText;
                _temperature.BackColor = Color.Transparent;
                _temperatureNote.ForeColor = SystemColors.GrayText;
                _temperatureNote.Text = _config.Watchdog.Enabled ? "No temperature sensor found." : "Watchdog disabled in config.";
                break;
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_runner is not null)
        {
            e.Cancel = true;
            var answer = MessageBox.Show(this, "A job is running. Abort it and close?", "GpuBenchRunner",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer == DialogResult.Yes)
            {
                _closeAfterJob = true;
                _runner.Abort("The app is closing.");
            }

            return;
        }

        SaveHistory();
        _appClosing.Cancel();
        _teraBoxTimer.Stop();
        _temperatureSource?.Dispose();
    }

    // ---------------------------------------------------------------- config

    private bool LoadConfig()
    {
        try
        {
            // Settings from an older runner kept them next to the exe; move them to %LocalAppData% once.
            foreach (var moved in AppPaths.MigrateUserFiles(AppPaths.ExampleConfigDir, _userDir))
                _console.Write(ConsoleLevel.Info, "app", $"Moved {moved} from the runner folder to {_userDir}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _console.Write(ConsoleLevel.Warning, "app", $"Could not move old settings to {_userDir}: {ex.Message}");
        }

        try
        {
            var (config, path) = ConfigLoader.Load(AppPaths.ExampleConfigDir, _userDir);
            _config = config;
            _history = FormHistory.Load(_userDir);
            FillHistory();
            _console.Write(ConsoleLevel.Info, "app", $"Config: {path}");
            foreach (var error in _config.Validate())
                _console.Write(ConsoleLevel.Warning, "app", "Config: " + error);
            return true;
        }
        catch (Exception ex)
        {
            _console.Write(ConsoleLevel.Error, "app", $"Could not load the config: {ex.Message}");
            return false;
        }
    }

    private void FillHistory()
    {
        Fill(_brand, _history.Brands);
        Fill(_model, _history.Models);
        Fill(_variant, _history.Variants);
        Fill(_suffix, _history.Suffixes);

        static void Fill(ComboBox box, List<string> values)
        {
            var text = box.Text;
            box.Items.Clear();
            box.Items.AddRange([.. values]);
            box.Text = text;
        }
    }

    private void SaveHistory()
    {
        FormHistory.Remember(_history.Brands, _brand.Text);
        FormHistory.Remember(_history.Models, _model.Text);
        FormHistory.Remember(_history.Variants, _variant.Text);
        FormHistory.Remember(_history.Suffixes, _suffix.Text);
        try
        {
            _history.Save(_userDir);
            FillHistory();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _console.Write(ConsoleLevel.Warning, "app", $"Could not save the form history: {ex.Message}");
        }
    }

    private void SaveStepSettings(StepRow row)
    {
        var exe = row.ExePath.Text.Trim();
        var folder = row.Folder.Text.Trim();
        if (exe == row.Config.ExePath && folder == row.Config.LocalFolder)
            return;

        var id = row.Config.Id;
        SaveLocal($"{row.Config.DisplayName} settings saved.", () =>
        {
            ConfigLoader.SetLocalStepValue(_userDir, id, "exePath", exe);
            return ConfigLoader.SetLocalStepValue(_userDir, id, "localFolder", folder);
        });
        var exeChanged = exe != row.Config.ExePath;
        row.Config.ExePath = exe;
        row.Config.LocalFolder = folder;
        RefreshTargets();

        // First launch: GPU-Z's path was not set at startup, so detect the card (model, PCIe lanes) once it is.
        if (exeChanged && id == "gpuz" && _dumpCard is null && _runner is null && File.Exists(exe))
            _ = DetectCardAsync(fillModel: string.IsNullOrWhiteSpace(_model.Text));
    }

    private void SaveTeraBoxPath()
    {
        var path = _teraBoxPath.Text.Trim();
        if (path == _config.TeraBox.ClientExePath)
            return;
        _config.TeraBox.ClientExePath = path;
        SaveLocal("TeraBox client path saved.", () => ConfigLoader.SetLocalValue(_userDir, ["teraBox", "clientExePath"], path));
        _ = EnsureTeraBoxAsync();
    }

    // ---------------------------------------------------------------- TeraBox

    private TeraBoxClient TeraBox() => new(_config.TeraBox.ClientExePath, launchAsUser: AppInfo.IsElevated);

    /// <summary>
    /// Starts the TeraBox client unless it is running (on launch, when its path is chosen, after a passed job) and logs
    /// the outcome. Its folder backup uploads the synced folders, so a missing or stopped client is a warning.
    /// </summary>
    private async Task EnsureTeraBoxAsync()
    {
        if (_teraBoxStarting)
            return;

        _teraBoxStarting = true;
        try
        {
            var client = TeraBox();
            if (!client.IsRunning() && File.Exists(client.ExePath))
                ShowTeraBox("Starting TeraBox…", SystemColors.GrayText, null);

            var status = await client.EnsureRunningAsync(_appClosing.Token);
            _console.Write(status.State switch
            {
                TeraBoxState.Started => ConsoleLevel.Success,
                TeraBoxState.Running => ConsoleLevel.Info,
                _ => ConsoleLevel.Warning,
            }, "terabox", status.Message);
            ShowTeraBox(status);
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
        finally
        {
            _teraBoxStarting = false;
        }
    }

    /// <summary>
    /// Greyed out until a client path is set, and while a job runs: TeraBox's window would cover the benchmark being
    /// captured.
    /// </summary>
    private void UpdateTeraBoxOpen() =>
        _teraBoxOpen.Enabled = _runner is null && !string.IsNullOrWhiteSpace(_teraBoxPath.Text);

    /// <summary>The Open button: starts TeraBox if it is not running, otherwise brings its window to the front.</summary>
    private async Task OpenTeraBoxAsync()
    {
        SaveTeraBoxPath(); // a path typed but not yet saved (the box may still have focus)
        var client = TeraBox();
        if (!client.IsRunning())
        {
            await EnsureTeraBoxAsync();
            return;
        }

        try
        {
            var status = await client.OpenAsync(_appClosing.Token);
            _console.Write(ConsoleLevel.Info, "terabox", status.Message);
            ShowTeraBox(status);
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
    }

    /// <summary>Every 15 s: shows whether the client still runs, and logs when it stops or comes back. Never starts it.</summary>
    private void RefreshTeraBox()
    {
        if (_teraBoxStarting)
            return;

        var status = TeraBox().Check();
        if (_teraBoxWasRunning is { } was && was != status.IsRunning)
        {
            _console.Write(status.IsRunning ? ConsoleLevel.Info : ConsoleLevel.Warning, "terabox",
                status.IsRunning ? "TeraBox is running again." : "TeraBox stopped: screenshots are saved but not uploaded until it runs again.");
        }

        ShowTeraBox(status);
    }

    private void ShowTeraBox(TeraBoxStatus status)
    {
        _teraBoxWasRunning = status.IsRunning;
        var text = status.State switch
        {
            TeraBoxState.Running => "TeraBox running: its folder backup uploads the synced folders.",
            TeraBoxState.Started => "TeraBox started: its folder backup uploads the synced folders.",
            TeraBoxState.NotSet => "No TeraBox client set: screenshots are not uploaded.",
            TeraBoxState.NotFound => "TeraBox client not found: screenshots are not uploaded.",
            _ => "TeraBox is not running: screenshots are not uploaded.",
        };
        ShowTeraBox(text, status.IsRunning ? Color.ForestGreen : Color.Firebrick, status.Message);
    }

    private void ShowTeraBox(string text, Color color, string? tooltip)
    {
        _teraBoxStatus.Text = text;
        _teraBoxStatus.ForeColor = color;
        _toolTip.SetToolTip(_teraBoxStatus, tooltip ?? text);
    }

    /// <summary>Writes one change to config.local.json, which only holds what this PC sets in the form.</summary>
    private void SaveLocal(string message, Func<string> write)
    {
        try
        {
            var path = write();
            _console.Write(ConsoleLevel.Info, "app", $"{message} ({path})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _console.Write(ConsoleLevel.Error, "app", $"Could not save {ConfigLoader.LocalFileName}: {ex.Message}");
        }
    }

    private void BrowseExe(TextBox target, string title, Action save)
    {
        using var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
        };
        var current = target.Text.Trim();
        if (File.Exists(current))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(current);
            dialog.FileName = Path.GetFileName(current);
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        target.Text = dialog.FileName;
        save();
    }

    private void BrowseFolder(StepRow row)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = $"Choose the synced folder for {row.Config.DisplayName}. The {(row.Config.SubfolderTemplate.Contains("brand", StringComparison.OrdinalIgnoreCase) ? "brand" : "model")} subfolder is added automatically.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
        };
        if (Directory.Exists(row.Folder.Text.Trim()))
            dialog.InitialDirectory = row.Folder.Text.Trim();

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        row.Folder.Text = dialog.SelectedPath;
        SaveStepSettings(row);
    }

    /// <summary>
    /// Opens the step's synced folder in Explorer: the card's subfolder (e.g. <c>FurMark\GTX 750</c>) when the card is
    /// filled in and that folder exists, otherwise the output folder itself.
    /// </summary>
    private void OpenFolder(StepRow row)
    {
        var folder = row.Folder.Text.Trim();
        if (!Directory.Exists(folder))
        {
            _console.Write(ConsoleLevel.Warning, row.Config.Id,
                string.IsNullOrEmpty(folder) ? "No output folder is set." : $"The output folder does not exist yet: {folder}");
            return;
        }

        var target = folder;
        var card = CurrentCard();
        if (!string.IsNullOrWhiteSpace(card.Brand) && !string.IsNullOrWhiteSpace(card.Model))
        {
            try
            {
                var subfolder = Path.GetDirectoryName(Path.Combine(folder, row.Config.BuildRelativeOutputPath(card)));
                if (Directory.Exists(subfolder))
                    target = subfolder;
            }
            catch (Exception ex) when (ex is FileNameTemplateException or ArgumentException)
            {
                // A template problem is shown in the "Saves into" column; open the output folder instead.
            }
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _console.Write(ConsoleLevel.Warning, row.Config.Id, $"Could not open {target}: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- card and validation

    private CardInfo CurrentCard() => new(_brand.Text.Trim(), _model.Text.Trim(), _variant.Text.Trim(), _suffix.Text.Trim());

    private List<string> CheckedStepIds() => _rows.Where(r => r.IsChecked).Select(r => r.Config.Id).ToList();

    private void RefreshTargets()
    {
        var card = CurrentCard();
        foreach (var row in _rows)
        {
            if (!row.Implemented)
                continue;
            try
            {
                row.SetTarget(string.IsNullOrWhiteSpace(card.Brand) || string.IsNullOrWhiteSpace(card.Model)
                    ? "—"
                    : row.Config.BuildRelativeOutputPath(card), _toolTip);
            }
            catch (Exception ex) when (ex is FileNameTemplateException or ArgumentException)
            {
                row.SetTarget(ex.Message, _toolTip);
            }
        }

        var problems = JobValidator.Validate(_config, card, CheckedStepIds());
        _problems.Text = problems.Count == 0 ? string.Empty : problems[0] + (problems.Count > 1 ? $" (+{problems.Count - 1} more)" : string.Empty);
        _start.Enabled = _runner is null && problems.Count == 0;
    }

    private async Task DetectCardAsync(bool fillModel)
    {
        var exe = _config.GetStep("gpuz")?.ExePath;
        if (!File.Exists(exe))
        {
            _console.Write(ConsoleLevel.Warning, "gpuz", "GPU-Z's executable is not set; cannot detect the card.");
            return;
        }

        // Startup detection and a GPU-Z path change can both ask; one GPU-Z at a time.
        if (_detecting)
            return;

        _detecting = true;
        _detect.Enabled = false;
        _detected.Text = "Reading GPU-Z dump…";
        try
        {
            var dumpPath = GpuZDump.NewDumpPath(Path.Combine(Path.GetTempPath(), "GpuBenchRunner"));
            var cards = await GpuZDump.RunAsync(exe, dumpPath, TimeSpan.FromSeconds(60), _appClosing.Token);
            _dumpCard = GpuZDump.PickDiscrete(cards);
            if (_dumpCard is null)
            {
                _detected.Text = "GPU-Z found no card.";
                _console.Write(ConsoleLevel.Warning, "gpuz", "The GPU-Z dump lists no card.");
                return;
            }

            foreach (var integrated in cards.Where(c => c.IsIntegrated && c != _dumpCard))
                _console.Write(ConsoleLevel.Info, "gpuz", $"Ignoring integrated GPU: {integrated.Name}.");
            WarnAboutSeveralGpus(cards);

            var lanes = _dumpCard.PcieLink is { } link ? $" · PCIe x{link.CurrentWidth} of x{link.SupportedWidth}" : string.Empty;
            _detected.Text = $"{_dumpCard.Name} · {_dumpCard.MemorySizeText} {_dumpCard.MemoryType}{lanes}";
            _console.Write(ConsoleLevel.Success, "gpuz", $"Detected {_dumpCard.Name}, {_dumpCard.MemorySizeText} {_dumpCard.MemoryType}.");
            if (fillModel)
                _model.Text = GpuZDump.SuggestModel(_dumpCard.Name);
            CheckPcieLink(_dumpCard);
            _integratedGpuNames = cards.Where(c => c.IsIntegrated).Select(c => c.Name).ToArray();
            if (_temperatureSource is not null)
                _temperatureSource.IntegratedGpuNames = _integratedGpuNames;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _detected.Text = "Detection failed.";
            _console.Write(ConsoleLevel.Error, "gpuz", $"GPU-Z dump failed: {ex.Message}");
        }
        finally
        {
            _detecting = false;
            _detect.Enabled = _runner is null;
        }
    }

    /// <summary>
    /// Warns when the card runs on fewer PCIe lanes than it supports (x16 card at x8, x4, x1) and puts the width in
    /// the suffix. PCIe versions are ignored: cards drop to a lower version at idle.
    /// </summary>
    private void CheckPcieLink(GpuZCard card)
    {
        var link = card.PcieLink;
        if (link is null)
        {
            _console.Write(ConsoleLevel.Info, "gpuz", $"Bus interface not reported as PCIe (\"{card.BusInterface}\"); lane check skipped.");
        }
        else if (link.IsNarrowed)
        {
            _console.Write(ConsoleLevel.Warning, "gpuz",
                $"The card runs at PCIe x{link.CurrentWidth} but supports x{link.SupportedWidth} ({card.BusInterface}). " +
                "Check the slot, riser and seating. Suffix set to include " + link.Suffix + ".");
        }
        else
        {
            _console.Write(ConsoleLevel.Info, "gpuz", $"PCIe link at full width: x{link.CurrentWidth} ({card.BusInterface}).");
        }

        _suffix.Text = PcieLink.ApplyToSuffix(_suffix.Text, link, _autoSuffix);
        _autoSuffix = link is { IsNarrowed: true } ? link.Suffix : null;
    }

    /// <summary>
    /// Several discrete GPUs (an SLI pair, a dual-GPU card such as the GTX 690, or a second card): the form and the GPU-Z
    /// screenshot use the first one GPU-Z lists, while the watchdog watches all of them and acts on the hottest.
    /// </summary>
    private void WarnAboutSeveralGpus(IReadOnlyList<GpuZCard> cards)
    {
        var discrete = cards.Where(c => !c.IsIntegrated).ToList();
        if (discrete.Count < 2)
            return;

        var names = discrete.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var found = names.Count == 1
            ? $"{discrete.Count} GPUs named {names[0]} (an SLI pair or a dual-GPU card)"
            : $"{discrete.Count} discrete GPUs: {string.Join(", ", discrete.Select(c => c.Name))}";
        _console.Write(ConsoleLevel.Warning, "gpuz",
            $"GPU-Z found {found}. The form and the GPU-Z screenshot use the first one listed ({discrete[0].Name}); " +
            "the temperature watchdog watches all of them and acts on the hottest.");
    }

    // ---------------------------------------------------------------- temperature

    private void StartTemperatureMonitor()
    {
        _temperatureSource = new LibreHardwareMonitorSource { IntegratedGpuNames = _integratedGpuNames };
        _watchdog = new TemperatureWatchdog(_temperatureSource, _config.Watchdog, _events);
        var watchdog = _watchdog;
        _ = Task.Run(() => watchdog.RunAsync(_appClosing.Token));
    }

    // ---------------------------------------------------------------- job

    private async Task StartJobAsync()
    {
        var card = CurrentCard();
        var stepIds = CheckedStepIds();
        var problems = JobValidator.Validate(_config, card, stepIds);
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
                _console.Write(ConsoleLevel.Error, "app", problem);
            return;
        }

        SaveHistory();
        foreach (var row in _rows)
            row.SetState(StepState.Pending);

        var planned = _rows.Where(r => r.IsChecked)
            .Select(r => new PlannedStep(CreateStep(r.Config.Id), r.Config))
            .ToList();
        var runner = new JobRunner(planned, card, _config.ResolveStagingFolder(), _events);
        _runner = runner;
        SetRunning(true);
        _watchdog?.SetJob(runner.Abort);

        try
        {
            var result = await Task.Run(() => runner.RunAsync());
            _countdown.Text = string.Empty;
            _countdown.ForeColor = result.Outcome == JobOutcome.Passed ? Color.ForestGreen : Color.Firebrick;
            _countdown.Text = result.Outcome switch
            {
                JobOutcome.Passed => $"Passed: {result.SavedFiles.Count} screenshot(s) saved.",
                JobOutcome.Aborted => "Aborted: nothing saved to the synced folder.",
                _ => "Failed: nothing saved to the synced folder.",
            };

            // New screenshots are in the synced folders: make sure the client is there to upload them.
            if (result.Outcome == JobOutcome.Passed)
                await EnsureTeraBoxAsync();
        }
        catch (Exception ex)
        {
            _console.Write(ConsoleLevel.Error, "app", $"The runner stopped unexpectedly: {ex.Message}");
        }
        finally
        {
            _watchdog?.SetJob(null);
            _runner = null;
            SetRunning(false);
            if (_closeAfterJob)
                Close();
        }
    }

    private IBenchmarkStep CreateStep(string id) => id switch
    {
        "gpuz" => new GpuZStep(_dumpCard?.Name),
        "furmark" => new FurMarkStep(),
        "occt" => new OcctStep(),
        "heaven" => new HeavenStep(),
        _ => throw new NotSupportedException($"Step '{id}' is not implemented yet."),
    };

    private void SetRunning(bool running)
    {
        _cancel.Enabled = running;
        _detect.Enabled = !running;
        foreach (var field in new Control[] { _brand, _model, _variant, _suffix, _teraBoxPath, _teraBoxBrowse })
            field.Enabled = !running;
        UpdateTeraBoxOpen();
        foreach (var row in _rows)
            row.UpdateEnabled(running);

        if (running)
            _countdown.ForeColor = SystemColors.ControlText;
        RefreshTargets();
    }
}
