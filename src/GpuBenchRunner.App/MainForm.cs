using GpuBenchRunner.App.Hardware;
using GpuBenchRunner.Core.Afterburner;
using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Drivers;
using GpuBenchRunner.Core.GpuZ;
using GpuBenchRunner.Core.Heaven;
using GpuBenchRunner.Core.Inventory;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Monitoring;
using GpuBenchRunner.Core.Naming;
using GpuBenchRunner.Core.Sounds;
using GpuBenchRunner.Core.Steps;
using GpuBenchRunner.Upload;

namespace GpuBenchRunner.App;

/// <summary>
/// The job form: card fields with autofill, one row per step (executable and output folder pickers), live GPU
/// temperature, a read-only console, a countdown, and Start / Cancel.
/// </summary>
internal sealed partial class MainForm : Form
{
    private static readonly string[] ImplementedSteps = ["gpuz", "furmark", "occt", "heaven", "game"];

    private readonly string _userDir = AppPaths.UserDataDir;
    private readonly ConsoleView _console = new() { Dock = DockStyle.Fill };
    private readonly Progress<JobEvent> _events;
    private readonly CancellationTokenSource _appClosing = new();

    private readonly ComboBox _brand = CardField();
    private readonly ComboBox _model = CardField();
    private readonly ComboBox _variant = CardField();
    private readonly ComboBox _suffix = CardField();
    private readonly Button _detect = new() { Text = "Detect with GPU-Z", AutoSize = true };
    private readonly Button _lookup = new() { Text = "Lookup", AutoSize = true, Enabled = false };
    private bool _lookingUp;
    private readonly Label _detected = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
    private readonly Label _temperature = new() { AutoSize = true, Font = new Font("Segoe UI", 16f, FontStyle.Bold), Text = "GPU — °C" };
    private readonly Label _temperatureNote = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Text = "Reading temperature…" };
    private readonly Label _usage = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Text = string.Empty };

    /// <summary>Which GPU the box shows: Hottest (the default) or one by its label; greyed out with one GPU.</summary>
    private readonly ComboBox _gpuPick = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, Enabled = false };
    private const string HottestGpu = "Hottest";
    private TemperatureEvent? _lastTemperature;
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
    private readonly Button _rerun = new() { Text = "Rerun failed", Width = 110, Height = 34, Enabled = false };

    /// <summary>What a Rerun failed would run after a failed job, and the passed steps it keeps; null when there is nothing to rerun.</summary>
    private RerunPlan? _rerunPlan;
    private readonly List<StepRow> _rows = [];
    private readonly ToolTip _toolTip = new();
    private readonly CheckBox _furMarkVsync = new() { Text = "FurMark VSync", AutoSize = true };

    // Inventory sheet (M4): load a card by its Card ID, write each step's result back after a job.
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly TextBox _cardId = new() { Width = 260 };
    private readonly Button _loadCard = new() { Text = "Load", AutoSize = true };
    private readonly Button _refreshCards = new() { Text = "Refresh", AutoSize = true };
    private SuggestionList<CardSummary> _cardSuggestions = null!; // made in WireEvents, once the box is on the form
    private readonly Dictionary<ComboBox, SuggestionList<string>> _fieldSuggestions = []; // Brand, Model, Variant, Suffix
    private InventoryService? _refreshingCards;
    private DateTime _cardsReadAt;
    private readonly Label _condition = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
    private readonly Button _writeResults = new() { Text = "Write results", AutoSize = true, Enabled = false };
    private readonly TextBox _sheetId = new() { Dock = DockStyle.Fill };
    private readonly Label _sheetStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
    private GoogleServiceAccount? _account;
    private InventoryService? _inventory;
    private InventoryCard? _loadedCard;
    private PendingResults? _pending;
    private bool _sheetBusy;

    private AppConfig _config = new();
    private FormHistory _history = new();
    private GpuZCard? _dumpCard;
    private bool _detecting;
    private string[] _integratedGpuNames = [];
    private string? _autoSuffix;
    private LibreHardwareMonitorSource? _temperatureSource;
    private TemperatureWatchdog? _watchdog;
    private JobRunner? _runner;
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Height = 300 };
    private TableLayoutPanel? _stepsTable;
    private TableLayoutPanel? _toolsTable;
    private DimmerPause? _dimmerPause;
    private JobLog? _jobLog;
    private readonly Button _openLog = new() { Text = "Open log", Width = 110, Height = 34, Enabled = false };
    private bool _closeAfterJob;

    public MainForm()
    {
        Text = $"GpuBenchRunner {AppInfo.Version}";
        Icon = LoadAppIcon();
        Width = 1330;
        Height = 960;
        // Small enough to fit a 1920x1080 screen at 150% scaling (1280x~690 usable in scaled units).
        MinimumSize = new Size(800, 520);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);

        // The text and controls follow the display scale but the window size does not, so size it here: 1330x960 at
        // 100% (tall enough for the five step rows and a console of about 20 lines), scaled up on a scaled display.
        // When that is larger than the screen (a 1080p TV at 150% needs 1995x1440), open maximized instead; the console
        // shrinks first.
        Load += (_, _) =>
        {
            var scale = DeviceDpi / 96.0;
            var area = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size((int)(800 * scale), (int)(520 * scale));
            var size = new Size((int)(1330 * scale), (int)(960 * scale));
            if (size.Width > area.Width || size.Height > area.Height)
            {
                WindowState = FormWindowState.Maximized;
            }
            else
            {
                Size = size;
                Location = new Point(area.Left + (area.Width - size.Width) / 2, area.Top + (area.Height - size.Height) / 2);
            }

            FitTabs();
        };
        DpiChanged += (_, _) => BeginInvoke(FitTabs);
        Resize += (_, _) => FitTabs();

        _events = new Progress<JobEvent>(OnJobEvent);

        if (!LoadConfig())
        {
            Controls.Add(_console);
            return;
        }

        BuildLayout();
        WireEvents();
        RefreshTargets();

        // The slower startup work (sensors, sound devices, TeraBox, the sheet, GPU-Z) starts once the form is on screen.
        Shown += async (_, _) => await OnLoadedAsync();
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
        root.Controls.Add(BuildTabs(), 0, 1);

        var consoleBox = new GroupBox { Text = "Console", Dock = DockStyle.Fill, Padding = new Padding(6) };
        consoleBox.Controls.Add(_console);
        root.Controls.Add(consoleBox, 0, 2);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        bottom.Controls.AddRange([_start, _rerun, _cancel, _openLog, _countdown, _problems]);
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

        // Card ID + Load fill the fields below from the inventory sheet; optional, a typed card works too.
        fields.Controls.Add(new Label { Text = "Card ID", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 6, 3) }, 0, 0);
        var cardRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        _cardId.Margin = new Padding(3, 4, 3, 3);
        _condition.Margin = new Padding(8, 8, 8, 0);
        cardRow.Controls.AddRange([_cardId, _loadCard, _refreshCards, _condition, _writeResults]);
        fields.Controls.Add(cardRow, 1, 0);
        fields.SetColumnSpan(cardRow, 3);

        AddField(fields, 1, 0, "Brand", _brand);
        AddField(fields, 1, 2, "Model", _model);
        AddField(fields, 2, 0, "Variant", _variant);
        // The loaded card's Cooler Condition shares Suffix's cell, right after it, so the Card ID row stays short and
        // the Card box narrow enough for the GPU box beside it.
        var suffixCell = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        _suffix.Margin = new Padding(3);
        suffixCell.Controls.AddRange([_suffix, _coolerLabel, _cooler]);
        AddField(fields, 2, 2, "Suffix", suffixCell);
        var detectRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        detectRow.Controls.AddRange([_detect, _lookup, _detected]);
        _detected.Margin = new Padding(8, 8, 0, 0);
        fields.Controls.Add(detectRow, 0, 3);
        fields.SetColumnSpan(detectRow, 4);
        card.Controls.Add(fields);
        top.Controls.Add(card, 0, 0);

        var gpu = new GroupBox { Text = "GPU temperature", AutoSize = true, Padding = new Padding(10), MinimumSize = new Size(300, 0) };
        var temp = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        _gpuPick.Items.Add(HottestGpu);
        _gpuPick.SelectedIndex = 0;
        _gpuPick.SelectedIndexChanged += (_, _) =>
        {
            if (_lastTemperature is { } last)
                ShowTemperature(last);
        };
        _toolTip.SetToolTip(_gpuPick, "Which GPU to show (with an SLI pair or a dual-GPU card); the watchdog always acts on the hottest");
        temp.Controls.AddRange([_gpuPick, _temperature, _temperatureNote, _usage]);
        gpu.Controls.Add(temp);
        top.Controls.Add(gpu, 1, 0);
        return top;
    }

    private static void AddField(TableLayoutPanel table, int row, int column, string label, Control field)
    {
        table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 6, 3) }, column, row);
        table.Controls.Add(field, column + 1, row);
    }

    /// <summary>
    /// The Steps tab (the step rows and their options; shown when the form opens), the Tools tab (TeraBox, MSI
    /// Afterburner, the inventory sheet and the sounds) and the Driver tab (v1.4.0). Only the Steps tab's height is taken from the window, so the
    /// console keeps its room on a scaled display, and new tool rows don't push it down.
    /// </summary>
    private Control BuildTabs()
    {
        _stepsTable = GridTable();
        _toolsTable = GridTable();
        BuildSteps(_stepsTable);
        BuildTools(_toolsTable);
        var driverTable = GridTable();
        BuildDriverTab(driverTable);

        _tabs.TabPages.Add(TabPage("Steps", _stepsTable));
        _tabs.TabPages.Add(TabPage("Tools", _toolsTable));
        _tabs.TabPages.Add(TabPage("Driver", driverTable));
        _tabs.SelectedIndex = 0;
        _soundVolume.BackColor = SystemColors.Window; // a tab page is white; a slider can't be transparent
        return _tabs;

        static TabPage TabPage(string text, Control content)
        {
            var page = new TabPage(text) { Padding = new Padding(8), AutoScroll = true, UseVisualStyleBackColor = true };
            page.Controls.Add(content);
            return page;
        }
    }

    /// <summary>
    /// The 9-column grid both tabs use. Text columns share the width by percent; the "saves into" and state columns
    /// have a fixed width so typing a long card name never resizes the table.
    /// </summary>
    private static TableLayoutPanel GridTable()
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 9 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return table;
    }

    /// <summary>
    /// Makes the tabs as tall as the taller tab's content (the Steps tab), so neither scrolls and the console gets the
    /// rest. Run once the form has its display scale, and again when that changes.
    /// </summary>
    private void FitTabs()
    {
        if (_stepsTable is null || _toolsTable is null || !_tabs.IsHandleCreated)
            return;
        var width = Math.Max(1, _tabs.DisplayRectangle.Width - _tabs.TabPages[0].Padding.Horizontal);
        var content = new[] { _stepsTable, _toolsTable, _driverTable }
            .Where(t => t is not null)
            .Max(t => t!.GetPreferredSize(new Size(width, 0)).Height);
        var chrome = _tabs.Height - _tabs.DisplayRectangle.Height;
        _tabs.Height = content + _tabs.TabPages[0].Padding.Vertical + chrome + 2;
    }

    private void BuildSteps(TableLayoutPanel table)
    {

        var setLine = BuildStepSetLine();
        table.Controls.Add(setLine, 0, 0);
        table.SetColumnSpan(setLine, 9);

        string[] headers = ["Step", "Executable", "", "Output folder (synced)", "", "", "Saves into", "State", "Passed"];
        for (var i = 0; i < headers.Length; i++)
        {
            var header = new Label { Text = headers[i], AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
            table.Controls.Add(header, i, 1);
            if (headers[i] == "Passed")
                _toolTip.SetToolTip(header, "The step's checkbox in the inventory sheet for the loaded card (POST?, Stress Test?, VRAM Test?, Benchmark?)");
        }

        var rowIndex = 2;
        foreach (var step in _config.Steps)
        {
            var implemented = ImplementedSteps.Contains(step.Id, StringComparer.OrdinalIgnoreCase);
            var row = new StepRow(step, implemented, "Coming in M2");
            row.AddTo(table, rowIndex++);
            _rows.Add(row);

            if (step.Id.Equals("furmark", StringComparison.OrdinalIgnoreCase))
                AddOptionsRow(table, rowIndex++, row.Options = BuildFurMarkOptions(step));
            else if (step.Id.Equals("occt", StringComparison.OrdinalIgnoreCase))
                AddOptionsRow(table, rowIndex++, row.Options = BuildOcctOptions(step));
            else if (step.Id.Equals("heaven", StringComparison.OrdinalIgnoreCase))
                AddOptionsRow(table, rowIndex++, row.Options = BuildHeavenOptions(step));
            else if (step.Id.Equals("game", StringComparison.OrdinalIgnoreCase))
            {
                AddOptionsRow(table, rowIndex++, row.Options = BuildGameOptions(step));
                row.ExePath.Text = step.ExePath; // Steam's exe, found from its registry key when not set
            }

            row.UpdateEnabled(jobRunning: false);
        }
    }

    private void BuildTools(TableLayoutPanel table)
    {
        var rowIndex = 0;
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
        table.SetColumnSpan(teraBoxTail, 6);
        rowIndex++;

        AddAfterburnerRow(table, rowIndex++);

        // The inventory sheet's link or ID; the service account key sits in %LocalAppData%\GpuBenchRunner.
        table.Controls.Add(new Label { Text = "Inventory sheet", AutoSize = true, Anchor = AnchorStyles.Left }, 0, rowIndex);
        _sheetId.Text = InventoryConfig.ParseSpreadsheetId(_config.Inventory.SpreadsheetId);
        _toolTip.SetToolTip(_sheetId, "Paste the Google Sheets link or its ID");
        table.Controls.Add(_sheetId, 1, rowIndex);
        _sheetStatus.Margin = new Padding(3, 8, 0, 0);
        table.Controls.Add(_sheetStatus, 3, rowIndex);
        table.SetColumnSpan(_sheetStatus, 6);
        rowIndex++;

        AddSoundRow(table, rowIndex++);
        AddUpdateRow(table, rowIndex);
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
        table.SetColumnSpan(options, 8);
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
        var resolution = OptionBox(Resolutions.All, heaven.GetOption(HeavenSettings.ResolutionKey, Resolutions.Default));
        resolution.SelectedIndex = Resolutions.IndexOf(heaven.GetOption(HeavenSettings.ResolutionKey, Resolutions.Default)); // unknown → 1920x1080
        _toolTip.SetToolTip(resolution, "Heaven's window size; a smaller one for legacy cards that don't run well at 1080p");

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
        resolution.SelectedIndexChanged += (_, _) => Save(HeavenSettings.ResolutionKey, resolution);

        var panel = OptionsPanel();
        panel.Controls.AddRange(
        [
            OptionLabel("Heaven API"), api,
            OptionLabel("Quality"), quality,
            OptionLabel("Tessellation"), tessellation,
            OptionLabel("Resolution"), resolution,
            new Label { Text = "Set per GPU. Windowed, no AA, stereo 3D or multi-monitor.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(12, 6, 0, 0) },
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
        AddRunTimer(panel, furmark);
        _furMarkVsync.Margin = new Padding(12, 5, 3, 0);
        panel.Controls.AddRange([_furMarkVsync, note]);

        _furMarkVsync.CheckedChanged += (_, _) =>
        {
            furmark.Vsync = _furMarkVsync.Checked;
            var on = furmark.Vsync;
            SaveLocal($"FurMark VSync {(on ? "on" : "off")}.", () => ConfigLoader.SetLocalStepValue(_userDir, furmark.Id, "vsync", on));
        };
        return panel;
    }

    private Control BuildOcctOptions(StepConfig occt)
    {
        var panel = OptionsPanel();
        AddRunTimer(panel, occt);
        return panel;
    }

    /// <summary>
    /// "Run for [10] minutes": the step's own timer. A change is used at once and saved when the box has rested for a
    /// moment, so holding an arrow doesn't write the file (and a console line) for every minute passed.
    /// </summary>
    private void AddRunTimer(FlowLayoutPanel panel, StepConfig step)
    {
        var minutes = RunTimer.Minutes(step);
        RunTimer.SetMinutes(step, minutes); // what the box shows is what runs, also for a hand-written 90 seconds
        var saved = minutes;
        var box = new NumericUpDown
        {
            Minimum = RunTimer.MinMinutes,
            Maximum = RunTimer.MaxMinutes,
            Value = minutes,
            Width = 56,
            TextAlign = HorizontalAlignment.Right,
            Margin = new Padding(3, 3, 3, 0),
            AccessibleName = $"{step.DisplayName} minutes",
        };
        var rest = new System.Windows.Forms.Timer { Interval = 800 };
        box.Disposed += (_, _) => rest.Dispose();

        void Save()
        {
            rest.Stop();
            var value = (int)box.Value;
            if (value == saved)
                return;
            saved = value;
            SaveLocal($"{step.DisplayName} runs for {value} minute{(value == 1 ? string.Empty : "s")}.",
                () => ConfigLoader.SetLocalStepValue(_userDir, step.Id, "durationSeconds", step.DurationSeconds));
        }

        box.ValueChanged += (_, _) =>
        {
            RunTimer.SetMinutes(step, (int)box.Value);
            RefreshTargets(); // the file name may hold the minutes
            rest.Stop();
            rest.Start();
        };
        box.MouseWheel += (_, e) =>
        {
            // One minute a notch; Windows' scroll setting would make it three.
            ((HandledMouseEventArgs)e).Handled = true;
            box.Value = Math.Clamp(box.Value + Math.Sign(e.Delta), box.Minimum, box.Maximum);
        };
        rest.Tick += (_, _) => Save();
        box.Leave += (_, _) => Save();
        FormClosing += (_, _) => Save();
        _toolTip.SetToolTip(box, $"How long {step.DisplayName} runs, in minutes ({RunTimer.DefaultMinutes} by default, at least {RunTimer.MinMinutes})");

        panel.Controls.AddRange(
        [
            new Label { Text = "Run for", AutoSize = true, Margin = new Padding(3, 6, 0, 0) },
            box,
            new Label { Text = "minutes", AutoSize = true, Margin = new Padding(0, 6, 3, 0) },
        ]);
    }

    // ---------------------------------------------------------------- events

    private void WireEvents()
    {
        foreach (var field in new[] { _brand, _model, _variant, _suffix })
        {
            field.TextChanged += (_, _) => RefreshTargets();

            // Earlier values containing the typed text anywhere, like the Card ID box (the drop-down button still
            // lists them all, most recent first).
            var suggestions = new SuggestionList<string>(field, this, value => value);
            _fieldSuggestions[field] = suggestions;
            field.KeyDown += (_, e) => suggestions.HandleKey(e);
        }
        FillHistory();

        foreach (var row in _rows)
        {
            row.Check.CheckedChanged += (_, _) =>
            {
                row.UpdateEnabled(_runner is not null);
                RememberTick(row);
                ShowMatchingSet();
                RefreshTargets();
            };
            row.ExePath.Leave += (_, _) => SaveStepSettings(row);
            row.Folder.Leave += (_, _) => SaveStepSettings(row);
            row.BrowseExe.Click += (_, _) => BrowseExe(row.ExePath, $"Choose the {row.Config.DisplayName} executable", () => SaveStepSettings(row));
            row.BrowseFolder.Click += (_, _) => BrowseFolder(row);
            row.OpenFolder.Click += (_, _) => OpenFolder(row);
            _toolTip.SetToolTip(row.OpenFolder, "Open this card's saved screenshot, or its folder in Explorer when it is not saved yet");
        }

        _teraBoxPath.Leave += (_, _) => SaveTeraBoxPath();
        _teraBoxTimer.Tick += (_, _) => RefreshTeraBox();
        _teraBoxBrowse.Click += (_, _) => BrowseExe(_teraBoxPath, "Choose the TeraBox client executable", SaveTeraBoxPath);
        _teraBoxPath.TextChanged += (_, _) => UpdateTeraBoxOpen();
        _teraBoxOpen.Click += async (_, _) => await OpenTeraBoxAsync();
        _toolTip.SetToolTip(_teraBoxOpen, "Start TeraBox, or bring its window to the front if it is running");
        UpdateTeraBoxOpen();
        WireAfterburner();
        WireSounds();
        WireStepSets();
        WireCooler();
        WireDriver();
        WireUpdates();
        _detect.Click += async (_, _) => await DetectCardAsync(fillModel: true);
        _lookup.Click += async (_, _) => await LookupCardAsync();
        _toolTip.SetToolTip(_lookup, "Open the detected card in TechPowerUp's database (GPU-Z's own Lookup: the board's page, else the GPU's)");
        _start.Click += async (_, _) => await StartJobAsync();
        _rerun.Click += async (_, _) => await StartJobAsync(_rerunPlan);
        _toolTip.SetToolTip(_rerun, "Run only the steps that failed or were skipped, for the same card; the passed steps' screenshots are kept");
        _cancel.Click += (_, _) => _runner?.Cancel("Cancelled by the operator.");
        _openLog.Click += (_, _) => OpenLatestLog();
        _toolTip.SetToolTip(_openLog, "Open the last job's log (the runner keeps the last 10 jobs' logs)");
        _console.LineWritten += line => _jobLog?.Write(line);
        _openLog.Enabled = JobLog.Latest(LogsFolder) is not null;

        _cardSuggestions = new SuggestionList<CardSummary>(_cardId, this, c => c.CardId, c => [c.Model, c.Condition]);
        _cardId.TextChanged += (_, _) => OnCardIdChanged();
        _cardId.KeyDown += async (_, e) =>
        {
            // With the suggestions open, the arrows and Enter pick a Card ID (filling the box, not loading it).
            if (_cardSuggestions.HandleKey(e) || e.KeyCode != Keys.Enter)
                return;
            e.SuppressKeyPress = true;
            if (_loadCard.Enabled)
                await LoadCardAsync();
        };
        _loadCard.Click += async (_, _) => await LoadCardAsync();
        _refreshCards.Click += async (_, _) => await RefreshCardsAsync(log: true);
        _writeResults.Click += async (_, _) => await WritePendingAsync();
        _toolTip.SetToolTip(_loadCard, "Fill Brand, Model and Variant from the inventory sheet (Enter in the Card ID box does the same)");
        _toolTip.SetToolTip(_refreshCards, "Read the Card IDs from the inventory sheet again, for the suggestions shown as you type");
        _toolTip.SetToolTip(_writeResults, "Send the last job's results to the inventory sheet; they could not be written when the job ended");
        _sheetId.Leave += (_, _) => SaveSheetId();
        ShowNoCard();
        UpdateInventoryControls();
    }

    private async Task OnLoadedAsync()
    {
        _console.Write(ConsoleLevel.Info, "app",
            $"GpuBenchRunner {AppInfo.Version} started{(AppInfo.IsElevated ? " as administrator" : string.Empty)} in {AppInfo.SinceStart.TotalSeconds:0.0} s.");
        await Task.Yield(); // let the form paint before the rest
        RestoreDimmersAfterCrash();
        _ = FinishUpdateAsync();
        if (!AppInfo.IsElevated)
            _console.Write(ConsoleLevel.Warning, "app", "Not running as administrator: GPU-Z needs admin rights and will fail.");

        // Safe Mode (a driver install, or Restart in Safe Mode): only the Driver tab's work, none of the bench's tools.
        await RefreshDriverCardAsync();
        if (WindowsBoot.InSafeMode)
        {
            await ResumeDriverInstallAsync();
            return;
        }

        StartTemperatureMonitor();
        _ = EnsureTeraBoxAsync();
        _teraBoxTimer.Start();
        ConnectInventory(log: true);
        CheckSoundDevice();

        // A driver install a restart interrupted carries on before GPU-Z reads the card.
        await ResumeDriverInstallAsync();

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
            case GameReadyEvent:
                _alerts.Play(AlertSound.GameReady);
                break;
            case TemperatureEvent temperature:
                ShowTemperature(temperature);
                break;
            case TemperatureWarningEvent:
                _alerts.Play(AlertSound.TemperatureWarning);
                break;
        }
    }

    private void ShowTemperature(TemperatureEvent e)
    {
        _lastTemperature = e;
        var readings = e.Readings ?? [];
        UpdateGpuPick(readings);

        // With several GPUs (SLI, a dual-GPU card) the box shows the hottest, or the one picked, and says which.
        var picked = _gpuPick.SelectedItem as string is { } label && label != HottestGpu
            ? readings.FirstOrDefault(r => r.Label == label)
            : null;
        var shown = picked ?? GpuReadings.Hottest(readings);
        var which = picked is not null ? picked.Label
            : e.GpuCount > 1 ? $"{e.GpuLabel}, hottest of {e.GpuCount} GPUs" : e.GpuLabel ?? "GPU";
        var celsius = picked?.Celsius ?? e.Celsius;
        var level = picked is null || !_config.Watchdog.Enabled ? e.Level : TemperatureWatchdog.Classify(picked.Celsius, _config.Watchdog);
        if (e.Level >= TemperatureLevel.Warning && picked is not null && picked.Label != e.GpuLabel)
            which += $"{Environment.NewLine}Hottest: {e.GpuLabel} at {e.Celsius:0} °C";
        _usage.Text = shown?.UsageAndFan ?? string.Empty;
        _temperature.Text = celsius is { } c ? $"GPU {c:0} °C" : "GPU — °C";
        switch (level)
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

    /// <summary>Keeps the GPU drop-down's list in step with the GPUs read; the choice stays while its GPU is there.</summary>
    private void UpdateGpuPick(IReadOnlyList<GpuReading> readings)
    {
        var labels = new[] { HottestGpu }.Concat(readings.Select(r => r.Label)).ToList();
        if (!labels.SequenceEqual(_gpuPick.Items.Cast<string>()))
        {
            var chosen = _gpuPick.SelectedItem as string;
            _gpuPick.Items.Clear();
            _gpuPick.Items.AddRange([.. labels]);
            _gpuPick.SelectedItem = chosen is not null && labels.Contains(chosen) ? chosen : HottestGpu;
        }

        _gpuPick.Enabled = readings.Count > 1;
    }

    /// <summary>Greyed out until GPU-Z has detected a card, during a job, and while a lookup runs.</summary>
    private void UpdateLookup() => _lookup.Enabled = _dumpCard is not null && _runner is null && !_lookingUp;

    /// <summary>
    /// Lookup: GPU-Z's own Lookup button pressed in a GPU-Z opened on the card (it alone can build TechPowerUp's
    /// board link), or the database's search for the model when that can't be done.
    /// </summary>
    private async Task LookupCardAsync()
    {
        if (_dumpCard is not { } card)
            return;

        _lookingUp = true;
        UpdateLookup();
        try
        {
            var gpuz = _config.GetStep("gpuz");
            var pressed = false;
            if (gpuz is not null && File.Exists(gpuz.ExePath))
            {
                _console.Write(ConsoleLevel.Info, "gpuz", $"Looking {card.Name} up through GPU-Z.");
                try
                {
                    pressed = await Task.Run(() => GpuLookup.PressGpuZLookupAsync(gpuz.ExePath, gpuz.WindowTitle, card.Name,
                        message => BeginInvoke(() => _console.Write(ConsoleLevel.Info, "gpuz", message)), _appClosing.Token));
                }
                catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    _console.Write(ConsoleLevel.Warning, "gpuz", $"GPU-Z's Lookup didn't work: {ex.Message}");
                }
            }

            if (!pressed)
            {
                var url = GpuLookup.SearchUrl(GpuZDump.SuggestModel(card.Name));
                _console.Write(ConsoleLevel.Info, "gpuz", $"Opening TechPowerUp's search for {GpuZDump.SuggestModel(card.Name)}.");
                using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _console.Write(ConsoleLevel.Warning, "gpuz", $"Could not open the browser: {ex.Message}");
        }
        finally
        {
            _lookingUp = false;
            UpdateLookup();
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
                _runner.Cancel("The app is closing.");
            }

            return;
        }

        if (_sheetBusy)
        {
            e.Cancel = true;
            _console.Write(ConsoleLevel.Info, "sheet", "Waiting for the inventory sheet; close again once it answers.");
            return;
        }

        if (_pending is not null)
        {
            var answer = MessageBox.Show(this,
                $"The last job's results for {_pending.CardId} are not written to the inventory sheet. They will be lost.{Environment.NewLine}{Environment.NewLine}Close anyway?",
                "GpuBenchRunner", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        SaveHistory();
        _appClosing.Cancel();
        _teraBoxTimer.Stop();
        _temperatureSource?.Dispose();
        _account?.Dispose();
        StopSounds();
        RestoreScreenDimmers();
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

        void Fill(ComboBox box, List<string> values)
        {
            var text = box.Text;
            box.Items.Clear();
            box.Items.AddRange([.. values]);
            if (_fieldSuggestions.TryGetValue(box, out var suggestions))
            {
                suggestions.Items = [.. values];
                suggestions.SetTextQuietly(text);
            }
            else
            {
                box.Text = text;
            }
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
        if (exeChanged && id == "game")
            FillGames(); // another Steam: which games it has installed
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

        // The card's screenshot when it is saved, else its brand or model subfolder, else the step's folder.
        var target = folder;
        var card = CurrentCard();
        if (!string.IsNullOrWhiteSpace(card.Brand) && !string.IsNullOrWhiteSpace(card.Model))
        {
            try
            {
                var screenshot = Path.Combine(folder, row.Config.BuildRelativeOutputPath(card));
                var subfolder = Path.GetDirectoryName(screenshot);
                if (File.Exists(screenshot))
                    target = screenshot;
                else if (Directory.Exists(subfolder))
                    target = subfolder;
            }
            catch (Exception ex) when (ex is FileNameTemplateException or ArgumentException)
            {
                // A template problem is shown in the "Saves into" column; open the output folder instead.
            }
        }

        // Through explorer.exe for a file too: the image opens in the default viewer as the signed-in user, not as admin
        // (the Photos app does not run elevated). The viewer is started by Explorer, not by the runner, so Windows'
        // focus-stealing rule could keep it behind the form: the runner, in front after the click, lets it come forward.
        try
        {
            AllowSetForegroundWindow(AsfwAny);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true })?.Dispose();
            _ = BringOpenedWindowForwardAsync(target, isFile: File.Exists(target));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _console.Write(ConsoleLevel.Warning, row.Config.Id, $"Could not open {target}: {ex.Message}");
        }
    }

    /// <summary>
    /// Allowing the viewer to come forward is not always enough (Photos often stays behind the form), so the runner,
    /// still in front, brings it forward itself: it waits up to 10 s for a window titled with the file's name (Photos'
    /// title is the file name; other viewers add their own name), or an Explorer window titled with the folder's name,
    /// and makes it the foreground window. It stops as soon as the form is no longer in front (the window came forward
    /// by itself, or the operator moved on).
    /// </summary>
    private async Task BringOpenedWindowForwardAsync(string target, bool isFile)
    {
        var name = isFile ? Path.GetFileNameWithoutExtension(target) : Path.GetFileName(target.TrimEnd('\\', '/'));
        if (name.Length == 0)
            return;

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(250);
            if (IsDisposed || ActiveForm != this)
                return;

            var window = WindowFinder.FindAll(name, WindowMatchMode.Contains)
                .FirstOrDefault(w => w.ProcessId != Environment.ProcessId && (isFile || IsExplorer(w.ProcessId)));
            if (window is not null)
            {
                WindowCapture.BringToFront(window.Handle);
                return;
            }
        }
    }

    private static bool IsExplorer(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            return process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Any process may take the foreground (until the next input), allowed by the process in front.</summary>
    private const int AsfwAny = -1;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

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
        _start.Enabled = _runner is null && !_driverBusy && !_updateBusy && problems.Count == 0;
        UpdateRerun();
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
            _detected.Text = $"{(_dumpCard.HasNoDriver ? $"{_dumpCard.GpuName} without a driver".TrimStart() : _dumpCard.Name)} · {_dumpCard.MemorySizeText} {_dumpCard.MemoryType}{lanes}";
            _console.Write(ConsoleLevel.Success, "gpuz", $"Detected {_dumpCard.Name}, {_dumpCard.MemorySizeText} {_dumpCard.MemoryType}.");
            if (_dumpCard.HasNoDriver)
            {
                _console.Write(ConsoleLevel.Warning, "gpuz",
                    $"The card has no driver, so GPU-Z can't tell its model{(_dumpCard.GpuName.Length > 0 ? $" (its GPU is {_dumpCard.GpuName})" : string.Empty)}. Install one on the Driver tab, or type the Model.");
            }
            else if (fillModel)
            {
                _model.Text = GpuZDump.SuggestModel(_dumpCard.Name);
            }

            CheckPcieLink(_dumpCard);
            _integratedGpuNames = cards.Where(c => c.IsIntegrated).Select(c => c.Name).ToArray();
            if (_temperatureSource is not null)
                _temperatureSource.IntegratedGpuNames = _integratedGpuNames;

            UpdateLookup();
            _ = RefreshDriverCardAsync();
            _afterburnerGpus = _dumpCard.HasNoDriver ? [] : AfterburnerGpu.FromGpuZ(cards); // no model to label with yet
            _ = LabelAfterburnerAsync();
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

    // ---------------------------------------------------------------- inventory sheet

    /// <summary>
    /// Signs in to the inventory sheet with the service account key, or says why it can't (no sheet set, no key). Only
    /// reads the key file; nothing is sent to Google until a card is loaded.
    /// </summary>
    private void ConnectInventory(bool log)
    {
        _inventory = null;
        _account?.Dispose();
        _account = null;

        var settings = _config.Inventory;
        var spreadsheetId = InventoryConfig.ParseSpreadsheetId(settings.SpreadsheetId);
        string status;
        var color = Color.Firebrick;
        if (spreadsheetId.Length == 0)
        {
            status = "No inventory sheet set: cards are typed by hand and no results are written.";
            color = SystemColors.GrayText;
        }
        else
        {
            var keyPath = settings.ResolveKeyPath();
            try
            {
                _account = GoogleServiceAccount.Load(keyPath, Http);
                var service = new InventoryService(new GoogleSheetsApi(Http, _account, spreadsheetId), settings);
                service.CardsRead += cards => OnCardsRead(service, cards);
                _inventory = service;
                status = $"Signed in as {_account.Email}: load a card by its Card ID.";
                color = Color.ForestGreen;
            }
            catch (InventoryException ex)
            {
                status = ex.Message + (File.Exists(keyPath) ? string.Empty : " Put the key downloaded from Google Cloud there.");
            }
        }

        _sheetStatus.Text = status;
        _sheetStatus.ForeColor = color;
        _toolTip.SetToolTip(_sheetStatus, status);
        if (log && spreadsheetId.Length > 0)
            _console.Write(_inventory is null ? ConsoleLevel.Warning : ConsoleLevel.Info, "sheet", status);

        // Suggest from the list saved last time right away, and read the sheet's current one in the background.
        _cardSuggestions.Items = spreadsheetId.Length == 0
            ? []
            : CardListCache.Load(_userDir, spreadsheetId, settings.SheetName)?.Cards ?? [];
        UpdateInventoryControls();
        if (_inventory is not null)
            _ = RefreshCardsAsync(log);
    }

    /// <summary>
    /// Reads the Card ID list from the sheet for the suggestions (the Refresh button, startup, a new sheet link, the end
    /// of a job). The list itself arrives through <see cref="OnCardsRead"/>, like after any other read of the sheet.
    /// </summary>
    private async Task RefreshCardsAsync(bool log)
    {
        if (_inventory is not { } inventory || _refreshingCards == inventory)
            return;

        _refreshingCards = inventory;
        UpdateInventoryControls();
        try
        {
            var cards = await inventory.ListCardsAsync(_appClosing.Token);
            if (log && inventory == _inventory)
                _console.Write(ConsoleLevel.Info, "sheet", $"Card ID suggestions: {cards.Count} cards read from the sheet.");
        }
        catch (InventoryException ex)
        {
            if (inventory == _inventory)
            {
                var kept = _cardSuggestions.Items.Count > 0 ? $" The suggestions keep the list saved last time ({_cardSuggestions.Items.Count} cards)." : string.Empty;
                _console.Write(ConsoleLevel.Warning, "sheet", $"Could not read the Card ID list for the suggestions: {ex.Message}{kept}");
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // The app is closing, or another sheet link replaced this connection meanwhile.
        }
        finally
        {
            if (_refreshingCards == inventory)
                _refreshingCards = null;
            if (!IsDisposed)
                UpdateInventoryControls();
        }
    }

    /// <summary>
    /// Every read of the sheet brings its card list: show it in the suggestions and save it for next time. Raised on a
    /// background thread; a list from a connection replaced since (another sheet link) is dropped.
    /// </summary>
    private void OnCardsRead(InventoryService service, IReadOnlyList<CardSummary> cards)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (service != _inventory || IsDisposed)
                    return;
                _cardsReadAt = DateTime.UtcNow;
                _cardSuggestions.Items = cards;
                try
                {
                    CardListCache.Save(_userDir, InventoryConfig.ParseSpreadsheetId(_config.Inventory.SpreadsheetId),
                        _config.Inventory.SheetName, cards, DateTimeOffset.Now);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _console.Write(ConsoleLevel.Warning, "sheet", $"Could not save the Card ID list to {CardListCache.FileName}: {ex.Message}");
                }
            });
        }
        catch (InvalidOperationException)
        {
            // The form's window is gone (closing).
        }
    }

    private void SaveSheetId()
    {
        var id = InventoryConfig.ParseSpreadsheetId(_sheetId.Text);
        if (_sheetId.Text != id)
            _sheetId.Text = id; // a pasted link shows as its ID
        if (id == InventoryConfig.ParseSpreadsheetId(_config.Inventory.SpreadsheetId))
            return;

        _config.Inventory.SpreadsheetId = id;
        SaveLocal("Inventory sheet saved.", () => ConfigLoader.SetLocalValue(_userDir, ["inventory", "spreadsheetId"], id));
        UnloadCard();
        ConnectInventory(log: true);
    }

    private void UpdateInventoryControls()
    {
        var idle = _runner is null && !_sheetBusy;
        _loadCard.Enabled = idle && _inventory is not null && _cardId.Text.Trim().Length > 0;
        _refreshCards.Enabled = _runner is null && _inventory is not null && _refreshingCards is null;
        _writeResults.Visible = _pending is not null;
        _writeResults.Enabled = idle && _pending is not null && _inventory is not null;
        _cardId.Enabled = _sheetId.Enabled = _runner is null && !_sheetBusy;
        UpdateCoolerEnabled();
    }

    /// <summary>Typing another Card ID unloads the loaded card: a job then writes nothing until it is loaded.</summary>
    private void OnCardIdChanged()
    {
        if (_loadedCard is not null && !_cardId.Text.Trim().Equals(_loadedCard.CardId, StringComparison.OrdinalIgnoreCase))
            UnloadCard();
        UpdateInventoryControls();
    }

    private void UnloadCard()
    {
        if (_loadedCard is null)
            return;
        _loadedCard = null;
        ShowNoCard();
    }

    private void ShowNoCard()
    {
        _condition.Text = _config.Inventory.SpreadsheetId.Length == 0 ? string.Empty : "No card loaded: results are not written to the sheet.";
        _condition.ForeColor = SystemColors.GrayText;
        foreach (var row in _rows)
            row.SetPassed(null);
        ShowCooler([], null);
    }

    private async Task LoadCardAsync()
    {
        var cardId = _cardId.Text.Trim();
        if (cardId.Length == 0 || _inventory is not { } inventory)
            return;
        _cardSuggestions.Hide();
        if (!ConfirmDiscardPending("load another card"))
            return;

        _sheetBusy = true;
        UpdateInventoryControls();
        _condition.Text = "Loading…";
        _condition.ForeColor = SystemColors.GrayText;
        try
        {
            var lookup = await inventory.LoadAsync(cardId, _appClosing.Token);
            if (lookup.Card is not { } card)
            {
                _console.Write(ConsoleLevel.Error, "sheet", $"Card ID \"{cardId}\" is not in the inventory sheet; nothing was loaded.");
                UnloadCard();
                ShowNoCard();
                return;
            }

            if (lookup.Matches > 1)
            {
                _console.Write(ConsoleLevel.Warning, "sheet",
                    $"Card ID \"{cardId}\" is on {lookup.Matches} rows of the sheet; the first one (row {card.RowNumber}) is loaded and will get the results.");
            }

            ApplyCard(card);
        }
        catch (InventoryException ex)
        {
            _console.Write(ConsoleLevel.Error, "sheet", $"Could not load \"{cardId}\": {ex.Message}");
            UnloadCard();
            ShowNoCard();
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
        finally
        {
            _sheetBusy = false;
            UpdateInventoryControls();
        }
    }

    /// <summary>
    /// Fills the form from the card's row: Brand from Manufacturer, Model (GPU-Z's when the sheet's has a "?"), Variant,
    /// the Overall Condition and the Passed boxes. Warns about a card found defective before, and unticks FurMark for a
    /// passive card. Suffix stays as typed.
    /// </summary>
    private void ApplyCard(InventoryCard card)
    {
        _loadedCard = card;
        _cardSuggestions.SetTextQuietly(card.CardId); // same ID, the sheet's spelling: keeps the card loaded
        _brand.Text = card.Manufacturer;
        _variant.Text = card.Variant;
        if (!card.ModelIsUncertain)
        {
            _model.Text = card.Model;
        }
        else if (_dumpCard is { HasNoDriver: false })
        {
            _model.Text = GpuZDump.SuggestModel(_dumpCard.Name);
            _console.Write(ConsoleLevel.Warning, "sheet",
                $"The sheet's model \"{card.Model}\" has a question mark (not identified yet): using the model GPU-Z detected, \"{_model.Text}\".");
        }
        else
        {
            _model.Text = card.Model;
            _console.Write(ConsoleLevel.Warning, "sheet",
                $"The sheet's model \"{card.Model}\" has a question mark (not identified yet), and GPU-Z has not detected the card: check Model before starting.");
        }

        var condition = card.Condition.Length == 0 ? InventoryValues.Unknown : card.Condition;
        ShowCondition(condition);
        _ = LoadCoolerChoicesAsync(card);
        foreach (var row in _rows)
            row.SetPassed(card.Steps.TryGetValue(row.Config.Id, out var ticked) ? ticked : null);

        _console.Write(ConsoleLevel.Success, "sheet",
            $"Loaded {card.CardId} (row {card.RowNumber}): {string.Join(' ', new[] { card.Manufacturer, card.Model, card.Variant }.Where(s => s.Length > 0))}, {condition}.");
        if (card.IsDefective)
        {
            _console.Write(ConsoleLevel.Warning, "sheet",
                $"This card was found defective before (Overall Condition: {condition}). The form works as usual, e.g. to re-test it after a repair.");
        }

        if (card.IsPassive)
            UntickFurMarkForPassiveCard();
    }

    /// <summary>A passive card (no fans): FurMark is unticked for it, since its load would overheat the card.</summary>
    private void UntickFurMarkForPassiveCard()
    {
        if (_rows.FirstOrDefault(r => r.Config.Id == "furmark") is { } furmark && furmark.Check.Checked)
        {
            // For this card only: the remembered ticks keep FurMark for the next card.
            _notRemembering = true;
            try
            {
                furmark.Check.Checked = false;
            }
            finally
            {
                _notRemembering = false;
            }

            _console.Write(ConsoleLevel.Warning, "furmark",
                "Passive cooler: FurMark is unticked so its load doesn't overheat the card. Ticking it again asks to confirm at Start.");
        }
    }

    private void ShowCondition(string condition)
    {
        _condition.Text = $"Overall Condition: {condition}";
        _condition.ForeColor = condition.Equals(InventoryValues.FullyFunctional, StringComparison.OrdinalIgnoreCase) ? Color.ForestGreen
            : InventoryValues.IsDefective(condition) ? Color.Firebrick
            : SystemColors.ControlText;
    }

    /// <summary>
    /// With results not yet written, asks whether to discard them before <paramref name="action"/>. True = go on.
    /// </summary>
    private bool ConfirmDiscardPending(string action)
    {
        if (_pending is null)
            return true;

        var answer = MessageBox.Show(this,
            $"The last job's results for {_pending.CardId} are not written to the inventory sheet yet.{Environment.NewLine}{Environment.NewLine}" +
            $"Discard them and {action}? Choose No to keep them (Write results sends them).",
            "GpuBenchRunner", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
            return false;

        _console.Write(ConsoleLevel.Warning, "sheet", $"Discarded the unwritten results for {_pending.CardId}.");
        _pending = null;
        UpdateInventoryControls();
        return true;
    }

    /// <summary>After a job: writes its results to the loaded card's row, unless the operator cancelled it.</summary>
    private async Task WriteJobResultsAsync(InventoryCard? card, JobResult result)
    {
        if (card is null)
        {
            if (_inventory is not null && result.Outcome != JobOutcome.Cancelled)
                _console.Write(ConsoleLevel.Info, "sheet", "No card was loaded from the inventory sheet, so nothing is written there.");
            return;
        }

        if (InventoryResults.From(result) is not { } results)
        {
            _console.Write(ConsoleLevel.Info, "sheet", $"Cancelled: nothing is written to the inventory sheet for {card.CardId}.");
            return;
        }

        if (results.Stable is null)
        {
            _console.Write(ConsoleLevel.Info, "sheet",
                "Stable? and Overall Condition are left as they are: they need GPU-Z, OCCT VRAM and Unigine Heaven in the same job.");
        }

        await WriteResultsAsync(card.CardId, results);
    }

    private async Task WritePendingAsync()
    {
        if (_pending is { } pending)
            await WriteResultsAsync(pending.CardId, pending.Results);
    }

    /// <summary>
    /// Writes results to the card's row (3 attempts). When they can't be written they are kept, and the Write results
    /// button sends them later.
    /// </summary>
    private async Task WriteResultsAsync(string cardId, InventoryResults results)
    {
        if (_inventory is not { } inventory)
        {
            _pending = new PendingResults(cardId, results);
            _console.Write(ConsoleLevel.Warning, "sheet",
                $"The inventory sheet is not connected ({_sheetStatus.Text}); the results for {cardId} are kept for Write results.");
            UpdateInventoryControls();
            return;
        }

        _sheetBusy = true;
        UpdateInventoryControls();
        try
        {
            var row = await inventory.WriteAsync(cardId, results,
                (attempt, ex) => _console.Write(ConsoleLevel.Warning, "sheet",
                    $"Writing to the sheet failed (attempt {attempt} of {InventoryService.WriteAttempts}): {ex.Message} Trying again…"),
                _appClosing.Token);
            _pending = null;
            _console.Write(ConsoleLevel.Success, "sheet",
                $"Wrote {cardId} (row {row}): {results.Describe(_config.Inventory.Columns)}.");
            _alerts.Play(AlertSound.SheetWritten);

            if (_loadedCard is { } loaded && loaded.CardId.Equals(cardId, StringComparison.OrdinalIgnoreCase))
            {
                var steps = new Dictionary<string, bool>(loaded.Steps, StringComparer.OrdinalIgnoreCase);
                foreach (var (id, ticked) in results.Steps)
                    steps[id] = ticked;
                _loadedCard = loaded with { Steps = steps, Condition = results.Condition ?? loaded.Condition };
                foreach (var stepRow in _rows)
                    stepRow.SetPassed(steps.TryGetValue(stepRow.Config.Id, out var ticked) ? ticked : null);
                if (results.Condition is { } condition)
                    ShowCondition(condition);
            }
        }
        catch (InventoryException ex)
        {
            _pending = new PendingResults(cardId, results);
            _console.Write(ConsoleLevel.Warning, "sheet",
                $"Could not write the results for {cardId}: {ex.Message} They are kept: press Write results to send them.");
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
        finally
        {
            _sheetBusy = false;
            UpdateInventoryControls();
        }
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

    /// <summary>
    /// Rerun failed is offered after a failed job (not a Cancel or a watchdog abort), for the same card only: changing
    /// Brand, Model, Variant, Suffix or the loaded Card ID turns it off.
    /// </summary>
    private void UpdateRerun()
    {
        var plan = _rerunPlan;
        var sameCard = plan is not null && plan.Card == CurrentCard()
                       && string.Equals(plan.CardId, _loadedCard?.CardId, StringComparison.OrdinalIgnoreCase);
        _rerun.Enabled = _runner is null && !_updateBusy && sameCard;
        _rerun.Text = plan is null ? "Rerun failed" : $"Rerun failed ({plan.Steps.Count})";
    }

    private async Task StartJobAsync(RerunPlan? rerun = null)
    {
        var card = CurrentCard();
        var stepIds = rerun is null ? CheckedStepIds() : rerun.Steps.Select(s => s.Id).ToList();
        var problems = JobValidator.Validate(_config, card, stepIds);
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
                _console.Write(ConsoleLevel.Error, "app", problem);
            return;
        }

        if (!ConfirmDiscardPending("start a new job"))
            return;

        // GPU-Z's card against the form: a card loaded under the wrong Card ID, or one on fewer PCIe lanes than it has.
        if (CardCheck.Reasons(_dumpCard, card.Model) is { Count: > 0 } reasons)
        {
            var nl = Environment.NewLine;
            var answer = MessageBox.Show(this,
                string.Join(nl + nl, reasons) + nl + nl + "Start anyway?",
                "GpuBenchRunner", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                _console.Write(ConsoleLevel.Info, "app", "Job not started: " + string.Join(" ", reasons));
                return;
            }

            _console.Write(ConsoleLevel.Warning, "app", "Started anyway: " + string.Join(" ", reasons));
        }

        // A passive card had FurMark unticked when it was loaded; ticking it again needs a yes.
        if (_loadedCard is { IsPassive: true } passive && stepIds.Contains("furmark", StringComparer.OrdinalIgnoreCase))
        {
            var answer = MessageBox.Show(this,
                $"{passive.CardId} has a passive cooler (no fans). FurMark's unrealistic load can overheat it.{Environment.NewLine}{Environment.NewLine}Run FurMark on it anyway?",
                "GpuBenchRunner", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                _console.Write(ConsoleLevel.Info, "app", "Job not started: untick FurMark for this passive card, or confirm to run it.");
                return;
            }

            _console.Write(ConsoleLevel.Warning, "furmark", $"Running FurMark on {passive.CardId} despite its passive cooler, as confirmed.");
        }

        WarnOutdatedDriver();

        // A sound still ringing for the last job (or a test) stops; the chosen speaker may be gone after a card swap.
        _alerts.Acknowledge();
        _soundTestStop?.Cancel();
        CheckSoundDevice();

        // Results go to the card loaded when the job starts (the Card ID box is locked while it runs).
        var sheetCard = _loadedCard;
        SaveHistory();
        foreach (var row in _rows)
            row.SetState(StepState.Pending);

        var planned = (rerun?.Steps ?? _rows.Where(r => r.IsChecked).Select(r => r.Config))
            .Select(c => new PlannedStep(CreateStep(c), c))
            .ToList();
        _rerunPlan = null;
        StartJobLog(card);
        var runner = new JobRunner(planned, card, _config.ResolveStagingFolder(), _events, diagnosticsFolder: _jobLog?.Folder,
            carried: rerun?.Carried);
        _runner = runner;
        SetRunning(true);
        PauseScreenDimmers();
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
                JobOutcome.Cancelled => "Cancelled: nothing saved to the synced folder.",
                _ => "Failed: nothing saved to the synced folder.",
            };
            PlayJobEndSound(result);
            ReportSteamOffline(result);
            OfferRerun(runner, result, planned, card, sheetCard?.CardId);

            var jobEnded = DateTime.UtcNow;
            await WriteJobResultsAsync(sheetCard, result);

            // Cards may have been added to the sheet during the job: refresh the suggestions in the background, unless
            // writing the results just read the sheet.
            if (_cardsReadAt < jobEnded)
                _ = RefreshCardsAsync(log: false);

            // New screenshots are in the synced folders: make sure the client is there to upload them.
            if (result.Outcome == JobOutcome.Passed)
                await EnsureTeraBoxAsync();
        }
        catch (Exception ex)
        {
            _console.Write(ConsoleLevel.Error, "app", $"The runner stopped unexpectedly: {ex.Message}");
            PlayJobEndSound(new JobResult(JobOutcome.Failed, ex.Message, []));
        }
        finally
        {
            RestoreScreenDimmers();
            StopJobLog();
            _watchdog?.SetJob(null);
            _runner = null;
            SetRunning(false);
            if (_closeAfterJob)
                Close();
        }
    }

    /// <summary>The job logs' folder: the last <see cref="JobLog.Keep"/> jobs, each in its own folder.</summary>
    private string LogsFolder => Path.Combine(_userDir, "logs");

    /// <summary>Starts the job's log, named after its start and the card (Card ID when loaded, then brand and model).</summary>
    private void StartJobLog(CardInfo card)
    {
        try
        {
            var label = string.Join(' ', new[] { _loadedCard?.CardId, card.Brand, card.Model, card.Variant, card.Suffix }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            _jobLog = JobLog.Start(LogsFolder, DateTime.Now, label);
            _console.Write(ConsoleLevel.Info, "app", $"Job log: {_jobLog.FilePath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _jobLog = null;
            _console.Write(ConsoleLevel.Warning, "app", $"Could not start the job's log: {ex.Message}");
        }
    }

    private void StopJobLog()
    {
        _jobLog?.Dispose();
        _jobLog = null;
        _openLog.Enabled = JobLog.Latest(LogsFolder) is not null;
    }

    private void OpenLatestLog()
    {
        if (JobLog.Latest(LogsFolder) is not { } log)
        {
            _console.Write(ConsoleLevel.Info, "app", "No job has been logged yet.");
            return;
        }

        try
        {
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(log) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _console.Write(ConsoleLevel.Warning, "app", $"Could not open {log}: {ex.Message}");
        }
    }

    /// <summary>
    /// Hides a screen dimmer's overlay (Dimmer) for the job: the screenshots and pixel checks copy the screen, so they
    /// would come out dark. Shown again when the job ends, however it ends, or when the runner closes.
    /// </summary>
    private void PauseScreenDimmers()
    {
        try
        {
            _dimmerPause = ScreenDimmers.Pause(DimmerRecordPath);
            if (_dimmerPause.Windows.Count > 0)
                _console.Write(ConsoleLevel.Info, "app",
                    $"Paused {string.Join(", ", _dimmerPause.Programs)}'s screen dimming for the job, so screenshots aren't darkened; it comes back when the job ends.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _console.Write(ConsoleLevel.Warning, "app", $"Could not pause the screen dimmer: {ex.Message}. Screenshots may come out dark.");
        }
    }

    /// <summary>Where the runner notes a dimmer's hidden windows during a job, to show them again after a crash.</summary>
    private string DimmerRecordPath => Path.Combine(_userDir, "hidden-dimmers.json");

    /// <summary>At startup: shows a dimmer's windows that a crashed or killed runner left hidden.</summary>
    private void RestoreDimmersAfterCrash()
    {
        var restored = ScreenDimmers.RestoreAfterCrash(DimmerRecordPath);
        if (restored.Count > 0)
            _console.Write(ConsoleLevel.Warning, "app",
                $"The runner closed during a job without bringing back {string.Join(", ", restored)}'s screen dimming; it is back now.");
    }

    private void RestoreScreenDimmers()
    {
        if (_dimmerPause is not { } pause)
            return;
        _dimmerPause = null;
        pause.Dispose();
        if (pause.Windows.Count > 0 && !IsDisposed)
            _console.Write(ConsoleLevel.Info, "app", $"{string.Join(", ", pause.Programs)}'s screen dimming is back.");
    }

    /// <summary>After a failed job: the steps to rerun (failed or skipped) and the passed ones to keep, in run order.</summary>
    private void OfferRerun(JobRunner runner, JobResult result, IReadOnlyList<PlannedStep> planned, CardInfo card, string? cardId)
    {
        if (!JobRunner.CanRerun(result))
            return;
        var kept = runner.Passed;
        var steps = result.Steps.Keys
            .Where(id => !kept.Any(k => k.Planned.Config.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            .Select(id => _config.GetStep(id))
            .OfType<StepConfig>()
            .ToList();
        if (steps.Count == 0)
            return;

        _rerunPlan = new RerunPlan(card, cardId, steps, kept);
        _console.Write(ConsoleLevel.Info, "app",
            $"Rerun failed runs {string.Join(", ", steps.Select(s => s.DisplayName))} again for this card" +
            (kept.Count > 0 ? $", keeping {string.Join(", ", kept.Select(k => k.Planned.Config.DisplayName))}'s screenshots." : "."));
    }

    private IBenchmarkStep CreateStep(StepConfig config) => config.Id switch
    {
        "gpuz" => new GpuZStep(_dumpCard?.Name),
        "furmark" => new FurMarkStep(),
        "occt" => new OcctStep(),
        "heaven" => new HeavenStep(),
        "game" => CreateGameStep(config),
        _ => throw new NotSupportedException($"Step '{config.Id}' is not implemented yet."),
    };

    private void SetRunning(bool running)
    {
        _cancel.Enabled = running;
        _detect.Enabled = !running;
        UpdateLookup();
        foreach (var field in new Control[] { _brand, _model, _variant, _suffix, _teraBoxPath, _teraBoxBrowse, _afterburnerPath, _afterburnerBrowse, _afterburnerEnabled, _cardId, _sheetId, _stepSet, _saveStepSet })
            field.Enabled = !running;
        UpdateTeraBoxOpen();
        UpdateAfterburnerOpen();
        UpdateInventoryControls();
        UpdateDriverControls();
        UpdateUpdateControls();
        foreach (var row in _rows)
            row.UpdateEnabled(running);
        ShowMatchingSet();

        if (running)
            _countdown.ForeColor = SystemColors.ControlText;
        RefreshTargets();
    }
}

/// <summary>A failed job's rerun: the same card, the steps to run again, and the passed steps carried over.</summary>
internal sealed record RerunPlan(CardInfo Card, string? CardId, IReadOnlyList<StepConfig> Steps, IReadOnlyList<CarriedStep> Carried);

/// <summary>A job's results that could not be written to the inventory sheet yet.</summary>
internal sealed record PendingResults(string CardId, InventoryResults Results);
