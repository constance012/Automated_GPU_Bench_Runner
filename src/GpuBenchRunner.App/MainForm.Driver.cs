using System.Diagnostics;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Drivers;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Sounds;

namespace GpuBenchRunner.App;

/// <summary>
/// The Driver tab (v1.4.0): the card's installed driver against the newest known, Install driver (get the package,
/// DDU, restart, install, carrying on by itself after the restart), Add package…, Uninstall driver and restart, and
/// Restart in Safe Mode / Restart normally. Everything runs on demand, never during a job.
/// </summary>
internal sealed partial class MainForm
{
    private const string AmdDriverPage = "https://www.amd.com/en/support/download/drivers.html";
    private const string NvidiaDriverPage = "https://www.nvidia.com/en-us/drivers/";

    /// <summary>No overall timeout: a driver download takes minutes; lookups get their own 30 s.</summary>
    private static readonly HttpClient DriverHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly TextBox _dduPath = new() { Dock = DockStyle.Fill };
    private readonly Button _dduBrowse = new() { Text = "Browse…", AutoSize = true };
    private readonly Label _dduStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
    private readonly TextBox _driverCacheFolder = new() { Dock = DockStyle.Fill };
    private readonly Button _driverCacheBrowse = new() { Text = "Browse…", AutoSize = true };
    private readonly Button _driverCacheOpen = new() { Text = "Open", AutoSize = true, Margin = new Padding(0, 3, 6, 3) };
    private readonly Label _driverCacheStatus = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 8, 0, 0) };
    private readonly Label _driverCard = new() { AutoSize = true, Anchor = AnchorStyles.Left, Text = "Reading the card…" };
    private readonly Button _driverCheck = new() { Text = "Check for newer", AutoSize = true };
    private readonly Button _driverInstall = new() { Text = "Install driver", AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
    private readonly CheckBox _driverSafeMode = new() { Text = "Install in Safe Mode", AutoSize = true, Margin = new Padding(10, 7, 3, 3) };
    private readonly Button _driverAdd = new() { Text = "Add package…", AutoSize = true };
    private readonly ContextMenuStrip _driverAddMenu = new();
    private readonly Button _driverUninstall = new() { Text = "Uninstall driver and restart", AutoSize = true };
    private readonly Button _driverSafeRestart = new() { Text = "Restart in Safe Mode", AutoSize = true };
    private readonly Label _driverSignIn = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 8, 0, 0) };
    private TableLayoutPanel? _driverTable;
    private NvidiaDriverLookup? _nvidiaLookup;
    private DisplayAdapter? _adapter;
    private bool _driverBusy;

    /// <summary>Held by the runner that carries on an install, so a second one (started by hand too) leaves it alone.</summary>
    private Mutex? _driverInstallMutex;

    private DriverCache Drivers() => DriverCache.Load(_config.Driver.ResolveCacheFolder());

    private void BuildDriverTab(TableLayoutPanel table)
    {
        _driverTable = table;
        var row = 0;

        table.Controls.Add(new Label { Text = "DDU", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        _dduPath.Text = _config.Driver.DduPath;
        _toolTip.SetToolTip(_dduPath, "Display Driver Uninstaller.exe, which removes the old driver before an install");
        table.Controls.Add(_dduPath, 1, row);
        table.Controls.Add(_dduBrowse, 2, row);
        _dduStatus.Margin = new Padding(3, 8, 0, 0);
        table.Controls.Add(_dduStatus, 3, row);
        table.SetColumnSpan(_dduStatus, 6);
        row++;

        table.Controls.Add(new Label { Text = "Driver cache", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        _driverCacheFolder.Text = _config.Driver.CacheFolder;
        _driverCacheFolder.PlaceholderText = DriverConfig.DefaultCacheFolder;
        table.Controls.Add(_driverCacheFolder, 1, row);
        table.Controls.Add(_driverCacheBrowse, 2, row);
        var cacheTail = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        cacheTail.Controls.AddRange([_driverCacheOpen, _driverAdd, _driverCacheStatus]);
        table.Controls.Add(cacheTail, 3, row);
        table.SetColumnSpan(cacheTail, 6);
        row++;

        table.Controls.Add(new Label { Text = "Card", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        var cardLine = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        _driverCard.Margin = new Padding(3, 8, 8, 0);
        cardLine.Controls.AddRange([_driverCard, _driverCheck]);
        table.Controls.Add(cardLine, 1, row);
        table.SetColumnSpan(cardLine, 8);
        row++;

        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        _driverSafeMode.Checked = _config.Driver.InstallInSafeMode;
        actions.Controls.AddRange([_driverInstall, _driverSafeMode, _driverUninstall, _driverSafeRestart]);
        table.Controls.Add(actions, 1, row);
        table.SetColumnSpan(actions, 8);
        row++;

        table.Controls.Add(_driverSignIn, 1, row);
        table.SetColumnSpan(_driverSignIn, 8);
    }

    private void WireDriver()
    {
        _dduPath.Leave += (_, _) => SaveDduPath();
        _dduPath.TextChanged += (_, _) => UpdateDriverControls();
        _dduBrowse.Click += (_, _) => BrowseExe(_dduPath, "Choose Display Driver Uninstaller.exe", SaveDduPath);
        _driverCacheFolder.Leave += (_, _) => SaveDriverCacheFolder();
        _driverCacheBrowse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "Choose the folder driver packages are kept in", UseDescriptionForTitle = true };
            if (Directory.Exists(_config.Driver.ResolveCacheFolder()))
                dialog.InitialDirectory = _config.Driver.ResolveCacheFolder();
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _driverCacheFolder.Text = dialog.SelectedPath;
                SaveDriverCacheFolder();
            }
        };
        _driverCacheOpen.Click += (_, _) =>
        {
            var folder = _config.Driver.ResolveCacheFolder();
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        };
        _driverSafeMode.CheckedChanged += (_, _) =>
        {
            _config.Driver.InstallInSafeMode = _driverSafeMode.Checked;
            var on = _driverSafeMode.Checked;
            SaveLocal($"Install in Safe Mode {(on ? "on" : "off")}.", () => ConfigLoader.SetLocalValue(_userDir, ["driver", "installInSafeMode"], on));
        };
        _driverCheck.Click += async (_, _) => await CheckNewestDriverAsync(log: true);
        _driverInstall.Click += async (_, _) => await InstallDriverAsync();
        // Add package… asks what is added: an installer the runner unpacks, or a folder an installer unpacked itself to.
        _driverAddMenu.Items.Add("Installer or zip…", null, async (_, _) => await AddDriverPackageAsync(folder: false));
        _driverAddMenu.Items.Add("Unpacked folder…", null, async (_, _) => await AddDriverPackageAsync(folder: true));
        _driverAdd.Click += (_, _) => _driverAddMenu.Show(_driverAdd, new Point(0, _driverAdd.Height));
        _driverUninstall.Click += async (_, _) => await UninstallDriverAsync();
        _driverSafeRestart.Click += async (_, _) => await RestartSafeModeAsync();

        _toolTip.SetToolTip(_driverCheck, "Ask NVIDIA's driver lookup for the newest driver for this card (NVIDIA cards only)");
        _toolTip.SetToolTip(_driverInstall, "Get the newest driver for this card, remove its old one with DDU (another vendor's driver stays), restart Windows and install it; the runner carries on after the restart. With no old driver to remove it installs right away");
        _toolTip.SetToolTip(_driverSafeMode, "Run DDU in Safe Mode: one more restart (into Safe Mode, then back to normal Windows). Not used when there is no old driver to remove");
        _toolTip.SetToolTip(_driverAdd, "Add a driver you downloaded: its installer (.exe or .zip), or the folder it unpacked itself to (AMD's go to C:\\AMD)");
        _toolTip.SetToolTip(_driverUninstall, "Remove this card's driver with DDU and restart (another vendor's driver stays); nothing is installed after");
        _toolTip.SetToolTip(_driverCacheOpen, "Open the driver cache folder");
        UpdateDriverControls();
        ShowDriverCache();
        ShowSignIn();
    }

    private void SaveDduPath()
    {
        var path = _dduPath.Text.Trim();
        if (path == _config.Driver.DduPath)
            return;
        _config.Driver.DduPath = path;
        SaveLocal("DDU path saved.", () => ConfigLoader.SetLocalValue(_userDir, ["driver", "dduPath"], path));
        UpdateDriverControls();
    }

    private void SaveDriverCacheFolder()
    {
        var folder = _driverCacheFolder.Text.Trim();
        if (folder == _config.Driver.CacheFolder)
            return;
        _config.Driver.CacheFolder = folder;
        SaveLocal("Driver cache folder saved.", () => ConfigLoader.SetLocalValue(_userDir, ["driver", "cacheFolder"], folder));
        ShowDriverCache();
        ShowDriverCard();
    }

    private void UpdateDriverControls()
    {
        var idle = _runner is null && !_driverBusy && !_updateBusy;
        var ddu = File.Exists(_dduPath.Text.Trim());
        var safeMode = WindowsBoot.InSafeMode;
        _dduStatus.Text = string.IsNullOrWhiteSpace(_dduPath.Text) ? "Choose DDU to install or uninstall drivers." : ddu ? string.Empty : "DDU not found at this path.";
        _driverInstall.Enabled = idle && ddu && _adapter is not null && !safeMode;
        _driverUninstall.Enabled = idle && ddu && _adapter is not null;
        _driverCheck.Enabled = idle && _adapter?.Vendor == DriverVendor.Nvidia && !safeMode;
        _driverAdd.Enabled = idle;
        _driverSafeRestart.Enabled = idle;
        _driverSafeRestart.Text = safeMode ? "Restart normally" : "Restart in Safe Mode";
        foreach (var control in new Control[] { _dduPath, _dduBrowse, _driverCacheFolder, _driverCacheBrowse, _driverSafeMode })
            control.Enabled = idle;
        UpdateUpdateControls(); // never during a driver install
    }

    private void ShowDriverCache()
    {
        var cache = Drivers();
        _driverCacheStatus.Text = cache.Packages.Count == 0
            ? "No driver packages yet."
            : $"{cache.Packages.Count} package{(cache.Packages.Count == 1 ? string.Empty : "s")}: " +
              string.Join(", ", cache.Packages.OrderBy(p => p.Vendor).ThenByDescending(p => p.ParsedVersion).Select(p => p.Describe()));
    }

    private void ShowSignIn() =>
        _driverSignIn.Text = DisplayAdapters.AutoSignInOn()
            ? "Auto sign-in is on: after a restart Windows signs in and the runner carries on by itself."
            : "Auto sign-in is off: after a restart, sign in and the runner carries on (Microsoft's Autologon can sign in for you).";

    /// <summary>Reads Windows' display adapters (in the background) and shows the card's installed and newest known driver.</summary>
    private async Task RefreshDriverCardAsync()
    {
        try
        {
            var adapters = await Task.Run(DisplayAdapters.Read);
            var hadDriver = _adapter is { OnBasicDriver: false };
            _adapter = DisplayAdapters.Card(adapters, _integratedGpuNames);
            if (!hadDriver && _adapter is { OnBasicDriver: false })
                _temperatureSource?.FindGpusAgain(); // a card whose driver came after the start has no temperature yet
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            _adapter = null;
            _console.Write(ConsoleLevel.Warning, "driver", $"Could not read Windows' display adapters: {ex.Message}");
        }

        ShowDriverCard();
    }

    private void ShowDriverCard()
    {
        if (_adapter is not { HardwareId: { } id } adapter)
        {
            _driverCard.Text = "No NVIDIA or AMD card found.";
            UpdateDriverControls();
            return;
        }

        var installed = adapter.OnBasicDriver ? "no driver (Windows' basic display driver)" : $"driver {adapter.DisplayDriverVersion} installed";
        var newest = Drivers().NewestKnown(id);
        _driverCard.Text = $"{DriverCardName()} · {installed} · newest known: {newest ?? "none yet"}";
        UpdateDriverControls();
    }

    /// <summary>The card's name from GPU-Z or Windows; null without a driver, when both only say "Microsoft Basic Display Adapter".</summary>
    private string? KnownCardName() =>
        _adapter is not { OnBasicDriver: false } adapter ? null
        : _dumpCard is { HasNoDriver: false } card ? card.Name
        : adapter.Name;

    /// <summary>The card's name, or without a driver its GPU's name and device ID ("NVIDIA GP108, device 1D01").</summary>
    private string DriverCardName()
    {
        if (KnownCardName() is { } name)
            return name;
        if (_adapter is not { Vendor: { } vendor, HardwareId: { } id })
            return "the card";
        var gpu = _dumpCard is { GpuName.Length: > 0 } card ? card.GpuName : "card";
        return $"{VendorName(vendor)} {gpu}, device {id[^4..]}";
    }

    /// <summary>Asks NVIDIA for the newest driver for the card and remembers it; null when offline or not an NVIDIA card.</summary>
    private async Task<NvidiaDriver?> CheckNewestDriverAsync(bool log)
    {
        if (_adapter is not { Vendor: DriverVendor.Nvidia, HardwareId: { } id })
            return null;

        _driverBusy = true;
        UpdateDriverControls();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_appClosing.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            _nvidiaLookup ??= new NvidiaDriverLookup(DriverHttp);
            // By device ID first: a card keeps it without a driver, when it has no name. The name is the second try.
            var name = DriverCardName();
            var driver = await _nvidiaLookup.LatestForDeviceAsync(id, timeout.Token);
            if (driver is null && KnownCardName() is { } known && await _nvidiaLookup.FindProductAsync(known, timeout.Token) is { } product)
                driver = await _nvidiaLookup.LatestAsync(product, timeout.Token);
            if (driver is null)
            {
                _console.Write(ConsoleLevel.Warning, "driver", $"NVIDIA's driver lookup offers no driver for {name}. Add one by hand ({NvidiaDriverPage}).");
                return null;
            }

            var cache = Drivers();
            cache.RememberLatest(id, driver.Version);
            cache.Save();
            if (log)
            {
                var kind = driver.ForWindows8 ? "for Windows 8 64-bit" : driver.Whql ? "WHQL" : "not WHQL";
                _console.Write(ConsoleLevel.Info, "driver",
                    $"Newest driver for {name}: {driver.Name} {driver.Version} ({kind}, {driver.SizeText}){(cache.Find(DriverVendor.Nvidia, driver.Version) is not null ? ", already in the cache" : string.Empty)}.");
            }

            return driver;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException or IOException)
        {
            if (!_appClosing.IsCancellationRequested)
                _console.Write(ConsoleLevel.Warning, "driver", $"NVIDIA's driver lookup could not be reached ({ex.Message}); the cache is used.");
            return null;
        }
        finally
        {
            _driverBusy = false;
            ShowDriverCard();
        }
    }

    /// <summary>The package to install for the card: NVIDIA's newest (downloaded when not cached), else the newest cached one.</summary>
    private async Task<DriverPackage?> PackageForCardAsync(string hardwareId)
    {
        if (_adapter?.Vendor == DriverVendor.Nvidia && await CheckNewestDriverAsync(log: true) is { } driver)
        {
            var cache = Drivers(); // after the lookup, which saves what it found in the index
            if (cache.Find(DriverVendor.Nvidia, driver.Version) is { } cached)
                return cached;

            _driverBusy = true;
            UpdateDriverControls();
            var file = Path.Combine(cache.Folder, ".downloads", Path.GetFileName(driver.DownloadUrl.LocalPath));
            try
            {
                _console.Write(ConsoleLevel.Info, "driver", $"Downloading {driver.Version} ({driver.SizeText}) from {driver.DownloadUrl.Host}.");
                await _nvidiaLookup!.DownloadAsync(driver.DownloadUrl, file, StepProgress("Downloaded"), _appClosing.Token);
                var (package, _, pruned) = await DriverImport.AddAsync(cache, file, driver.ForWindows8, LogDriver, StepProgress("Unpacked"), _appClosing.Token);
                LogAdded(package, pruned);
                return package;
            }
            catch (OperationCanceledException)
            {
                return null; // app closing
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or DriverPackageException or UnauthorizedAccessException)
            {
                _console.Write(ConsoleLevel.Error, "driver", $"Could not get {driver.Version}: {ex.Message}");
                if (Drivers().Find(hardwareId) is { } fallback)
                {
                    _console.Write(ConsoleLevel.Warning, "driver", $"Using the cached {fallback.Describe()} instead.");
                    return fallback;
                }

                return null;
            }
            finally
            {
                DriverCache.TryDeleteFolder(Path.GetDirectoryName(file)!);
                _driverBusy = false;
                ShowDriverCache();
            }
        }

        if (Drivers().Find(hardwareId) is { } package2)
            return package2;

        var page = _adapter?.Vendor == DriverVendor.Amd ? AmdDriverPage : NvidiaDriverPage;
        _console.Write(ConsoleLevel.Error, "driver",
            $"No cached driver package supports this card ({hardwareId}). Download one from {page} and add it with Add package….");
        return null;
    }

    private async Task InstallDriverAsync()
    {
        if (!File.Exists(_config.Driver.DduPath))
            return;

        // Read again: the driver may have been uninstalled since the card was last read.
        _driverBusy = true;
        UpdateDriverControls();
        await RefreshDriverCardAsync();
        var removeOld = _adapter is not { } current || await Task.Run(() => InstalledDrivers.ToRemoveFor(current));
        _driverBusy = false;
        UpdateDriverControls();
        if (_adapter is not { HardwareId: { } hardwareId, Vendor: { } vendor } adapter)
            return;

        var package = await PackageForCardAsync(hardwareId);
        if (package is null)
            return;

        var safeMode = _config.Driver.InstallInSafeMode;
        var nl = Environment.NewLine;
        var installedText = !adapter.OnBasicDriver ? $"driver {adapter.DisplayDriverVersion} installed"
            : removeOld ? $"no driver installed, but Windows still has another card's {VendorName(vendor)} driver"
            : "no driver installed";
        var steps = removeOld
            ? $"DDU removes the {VendorName(vendor)} driver only ({OtherVendorName(vendor)}'s stays if installed), " +
              (safeMode
                  ? "in Safe Mode: Windows restarts into Safe Mode, runs DDU, restarts normally and installs the driver (two restarts)."
                  : "then Windows restarts and installs the driver (one restart).") +
              $"{nl}{nl}Save your work in other programs first. {(DisplayAdapters.AutoSignInOn() ? "Windows signs in by itself after the restart." : "Sign in after the restart; the runner carries on.")}"
            : $"There is no {VendorName(vendor)} driver to remove, so DDU and the restart are skipped: the driver installs right away (a few minutes; the screen may flicker).";
        var answer = MessageBox.Show(this,
            $"Install {package.Describe()} for {DriverCardName()} ({installedText})?{nl}{nl}{steps}",
            "GpuBenchRunner: install driver", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
        {
            _console.Write(ConsoleLevel.Info, "driver", "Driver install not started.");
            return;
        }

        if (!removeOld)
        {
            await InstallWithoutDduAsync(package, hardwareId, vendor);
            return;
        }

        _driverBusy = true;
        UpdateDriverControls();
        RefreshTargets();
        try
        {
            var state = new DriverInstallState
            {
                Phase = safeMode ? DriverInstallPhase.CleanInSafeMode : DriverInstallPhase.Install,
                PackageId = package.Id,
                HardwareId = hardwareId,
                CardName = DriverCardName(),
                StartedUtc = DateTime.UtcNow,
            };
            state.Save(_userDir);
            await ResumeTask.RegisterAsync(RunnerExe, _appClosing.Token);

            if (safeMode)
            {
                WindowsBoot.RunOnceAtNextSignIn(RunnerExe, ResumeTask.Argument);
                await WindowsBoot.SetSafeModeNextBootAsync(true, _appClosing.Token);
                _console.Write(ConsoleLevel.Info, "driver", "Restarting into Safe Mode in 10 seconds; DDU runs there.");
                await WindowsBoot.RestartAsync("GpuBenchRunner: restarting into Safe Mode to remove the old driver.", _appClosing.Token);
                return;
            }

            await RunDduAsync(vendor);
            _console.Write(ConsoleLevel.Info, "driver", $"Restarting Windows in 10 seconds; {package.Describe()} installs after the restart.");
            await WindowsBoot.RestartAsync($"GpuBenchRunner: restarting to install {package.Describe()}.", _appClosing.Token);
        }
        catch (Exception ex) when (ex is DriverPackageException or IOException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            _console.Write(ConsoleLevel.Error, "driver", $"Driver install stopped: {ex.Message}");
            await EndDriverInstallAsync();
            _driverBusy = false;
            UpdateDriverControls();
            RefreshTargets();
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
    }

    /// <summary>
    /// With no old driver to remove: installs right away, without DDU or a restart. Nothing is saved for a later start;
    /// when it is interrupted, Install driver finds whatever it left behind and runs DDU.
    /// </summary>
    private async Task InstallWithoutDduAsync(DriverPackage package, string hardwareId, DriverVendor vendor)
    {
        _driverBusy = true;
        UpdateDriverControls();
        RefreshTargets();
        try
        {
            _console.Write(ConsoleLevel.Info, "driver", $"No {VendorName(vendor)} driver to remove: DDU and the restart are skipped.");
            BlockWindowsDriverUpdates();
            await InstallPackageAsync(Drivers(), package, hardwareId, DriverCardName());
        }
        catch (Exception ex) when (ex is DriverPackageException or IOException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception or System.Management.ManagementException)
        {
            _console.Write(ConsoleLevel.Error, "driver", $"Driver install failed: {ex.Message}");
            _alerts.Play(AlertSound.JobFailed);
        }
        catch (OperationCanceledException)
        {
            return; // app closing
        }

        _driverBusy = false;
        await RefreshDriverCardAsync();
        RefreshTargets();

        // GPU-Z can name the card now, as at the start after a restart.
        if (File.Exists(_config.GetStep("gpuz")?.ExePath))
            await DetectCardAsync(fillModel: string.IsNullOrWhiteSpace(_model.Text));
    }

    /// <summary>Installs the package for the card and reports it, after a restart or right away.</summary>
    private async Task InstallPackageAsync(DriverCache cache, DriverPackage package, string hardwareId, string cardName)
    {
        var version = await DriverInstaller.InstallAsync(cache, package, hardwareId, LogDriver, _appClosing.Token);
        _console.Write(ConsoleLevel.Success, "driver", $"{cardName} now runs driver {version}.");
        _alerts.Play(AlertSound.SheetWritten);
    }

    private void BlockWindowsDriverUpdates()
    {
        if (WindowsDriverUpdates.Block())
            _console.Write(ConsoleLevel.Info, "driver", "Windows no longer installs drivers from Windows Update by itself (for any device; the README says how to undo it).");
    }

    private async Task RunDduAsync(DriverVendor vendor)
    {
        BlockWindowsDriverUpdates(); // before DDU: its cleaning ends with Windows looking for devices again, which would fetch a driver at once
        _console.Write(ConsoleLevel.Info, "driver",
            $"DDU is removing the {VendorName(vendor)} driver (a minute or two; the screen may flicker).");
        await Ddu.RunAsync(_config.Driver.DduPath, vendor, _appClosing.Token);
        _console.Write(ConsoleLevel.Success, "driver", $"DDU finished (its log: {Ddu.LogFolder(_config.Driver.DduPath)}).");
    }

    /// <summary>
    /// At startup: clears a Safe Mode mark (so the next restart is a normal one) and carries on with an install a restart
    /// interrupted: DDU in Safe Mode then a normal restart, or the install itself.
    /// </summary>
    private async Task ResumeDriverInstallAsync()
    {
        var inSafeMode = WindowsBoot.InSafeMode;
        if (inSafeMode)
        {
            // Cleared at once, so the restart after this is a normal one whatever happens here.
            await WindowsBoot.SetSafeModeNextBootAsync(false, _appClosing.Token);
            WindowsBoot.RemoveRunOnce();
            _console.Write(ConsoleLevel.Warning, "driver", "Windows is in Safe Mode: only the Driver tab works here. Restart normally when done.");
            _tabs.SelectedIndex = _tabs.TabPages.Count - 1;
        }

        if (DriverInstallState.Load(_userDir) is not { } state)
            return;

        _driverInstallMutex = new Mutex(initiallyOwned: true, @"Global\GpuBenchRunnerDriverInstall", out var first);
        if (!first)
        {
            _console.Write(ConsoleLevel.Warning, "driver", "Another GpuBenchRunner is carrying on the driver install; this one leaves it alone.");
            _driverInstallMutex.Dispose();
            _driverInstallMutex = null;
            return;
        }

        _driverBusy = true;
        UpdateDriverControls();
        RefreshTargets();
        _tabs.SelectedIndex = _tabs.TabPages.Count - 1;
        try
        {
            if (state.Phase == DriverInstallPhase.CleanInSafeMode)
            {
                if (!inSafeMode)
                    _console.Write(ConsoleLevel.Warning, "driver", "Windows did not start in Safe Mode; DDU runs in normal Windows instead.");
                await RunDduAsync(state.CleanVendor ?? throw new DriverPackageException($"{state.HardwareId} is no NVIDIA or AMD card."));
                (state with { Phase = DriverInstallPhase.Install }).Save(_userDir);
                _console.Write(ConsoleLevel.Info, "driver", "Restarting normally in 10 seconds; the driver installs after the restart.");
                await WindowsBoot.RestartAsync("GpuBenchRunner: restarting normally to install the driver.", _appClosing.Token);
                return;
            }

            if (inSafeMode)
            {
                _console.Write(ConsoleLevel.Warning, "driver", "A driver install waits for normal Windows: press Restart normally.");
                _driverBusy = false;
                UpdateDriverControls();
                return;
            }

            var cache = Drivers();
            var package = cache.Packages.FirstOrDefault(p => p.Id.Equals(state.PackageId, StringComparison.OrdinalIgnoreCase))
                          ?? throw new DriverPackageException($"The package {state.PackageId} is no longer in the driver cache ({cache.Folder}).");
            await Task.Delay(TimeSpan.FromSeconds(5), _appClosing.Token); // let Windows finish bringing the card up on its basic driver
            await InstallPackageAsync(cache, package, state.HardwareId, state.CardName);
            await EndDriverInstallAsync();
        }
        catch (Exception ex) when (ex is DriverPackageException or IOException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception or System.Management.ManagementException)
        {
            _console.Write(ConsoleLevel.Error, "driver", $"Driver install failed: {ex.Message}");
            _alerts.Play(AlertSound.JobFailed);
            await EndDriverInstallAsync();
        }
        catch (OperationCanceledException)
        {
            // App closing; the state file stays, so the install carries on at the next start.
            return;
        }

        _driverBusy = false;
        await RefreshDriverCardAsync();
        RefreshTargets();
    }

    /// <summary>Removes the state file and the resume task.</summary>
    private async Task EndDriverInstallAsync()
    {
        try
        {
            DriverInstallState.Delete(_userDir);
            WindowsBoot.RemoveRunOnce();
            await ResumeTask.RemoveAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _console.Write(ConsoleLevel.Warning, "driver", $"Could not clean up after the driver install: {ex.Message}");
        }
    }

    private async Task AddDriverPackageAsync(bool folder)
    {
        if (ChooseDriverSource(folder) is not { } source)
            return;

        _driverBusy = true;
        UpdateDriverControls();
        try
        {
            var cache = Drivers();
            var (package, added, pruned) = await DriverImport.AddAsync(cache, source, forWindows8: false, LogDriver, StepProgress("Unpacked"), _appClosing.Token);
            if (added)
                LogAdded(package, pruned);
        }
        catch (Exception ex) when (ex is DriverPackageException or IOException or UnauthorizedAccessException)
        {
            _console.Write(ConsoleLevel.Error, "driver", $"Could not add {Path.GetFileName(source)}: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            _driverBusy = false;
            ShowDriverCache();
            ShowDriverCard();
        }
    }

    /// <summary>
    /// An installer or zip, or an unpacked folder (AMD's unpack to C:\AMD, so that is where the folder picker opens).
    /// A picked .inf stands for its unpacked folder too.
    /// </summary>
    private string? ChooseDriverSource(bool folder)
    {
        if (folder)
        {
            using var picker = new FolderBrowserDialog
            {
                Description = "Choose the folder the driver's installer unpacked itself to (the one holding Setup.exe)",
                UseDescriptionForTitle = true,
                InitialDirectory = Directory.Exists(@"C:\AMD") ? @"C:\AMD" : string.Empty,
            };
            return picker.ShowDialog(this) == DialogResult.OK ? picker.SelectedPath : null;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "Add a driver package",
            Filter = "Driver installers (*.exe;*.zip)|*.exe;*.zip|A driver .inf in an unpacked folder (*.inf)|*.inf",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return null;

        // An .inf stands for its unpacked folder: the nearest folder above it holding the installer, else its own.
        var source = dialog.FileName;
        return source.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) ? UnpackedFolderOf(source) : source;
    }

    internal static string UnpackedFolderOf(string inf)
    {
        for (var dir = Path.GetDirectoryName(inf); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (File.Exists(Path.Combine(dir, "setup.exe")))
                return dir;
        }

        return Path.GetDirectoryName(inf)!;
    }

    private async Task UninstallDriverAsync()
    {
        if (_adapter?.Vendor is not { } vendor)
            return;

        var answer = MessageBox.Show(this,
            $"Remove the {VendorName(vendor)} driver of {DriverCardName()} with DDU and restart Windows? {OtherVendorName(vendor)}'s driver stays if installed.{Environment.NewLine}{Environment.NewLine}" +
            "Nothing is installed afterwards: the card runs on Windows' basic display driver until you press Install driver. Save your work in other programs first.",
            "GpuBenchRunner: uninstall driver", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
            return;

        _driverBusy = true;
        UpdateDriverControls();
        RefreshTargets();
        try
        {
            await RunDduAsync(vendor);
            _console.Write(ConsoleLevel.Info, "driver", "Restarting Windows in 10 seconds.");
            await WindowsBoot.RestartAsync("GpuBenchRunner: restarting after removing the driver.", _appClosing.Token);
        }
        catch (Exception ex) when (ex is DriverPackageException or IOException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            _console.Write(ConsoleLevel.Error, "driver", $"Uninstall stopped: {ex.Message}");
            _driverBusy = false;
            UpdateDriverControls();
            RefreshTargets();
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
    }

    private async Task RestartSafeModeAsync()
    {
        var toSafeMode = !WindowsBoot.InSafeMode;
        var answer = MessageBox.Show(this,
            (toSafeMode ? "Restart Windows into Safe Mode? The runner starts there by itself (only its Driver tab works in Safe Mode)." : "Restart Windows normally?") +
            $"{Environment.NewLine}{Environment.NewLine}Save your work in other programs first.",
            "GpuBenchRunner", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
            return;

        _driverBusy = true;
        UpdateDriverControls();
        try
        {
            if (toSafeMode)
            {
                WindowsBoot.RunOnceAtNextSignIn(RunnerExe, string.Empty);
                await WindowsBoot.SetSafeModeNextBootAsync(true, _appClosing.Token);
            }

            _console.Write(ConsoleLevel.Info, "driver", $"Restarting {(toSafeMode ? "into Safe Mode" : "normally")} in 10 seconds.");
            await WindowsBoot.RestartAsync(toSafeMode ? "GpuBenchRunner: restarting into Safe Mode." : "GpuBenchRunner: restarting normally.", _appClosing.Token);
        }
        catch (Exception ex) when (ex is DriverPackageException or IOException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            _console.Write(ConsoleLevel.Error, "driver", $"Restart stopped: {ex.Message}");
            WindowsBoot.RemoveRunOnce();
            _driverBusy = false;
            UpdateDriverControls();
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
    }

    /// <summary>At Start: a console warning when the card's driver is older than the newest known for it; the job goes on.</summary>
    private void WarnOutdatedDriver()
    {
        if (_adapter is not { HardwareId: { } id } adapter)
            return;
        if (adapter.OnBasicDriver)
        {
            _console.Write(ConsoleLevel.Warning, "driver", "The card has no driver installed (Windows' basic display driver); install one on the Driver tab.");
            return;
        }

        if (Drivers().NewestKnown(id) is { } newest && DriverVersions.CompareRelease(newest, adapter.DisplayDriverVersion) > 0)
            _console.Write(ConsoleLevel.Warning, "driver", $"The card runs driver {adapter.DisplayDriverVersion}; {newest} is newer (Driver tab).");
    }

    private void LogAdded(DriverPackage package, IReadOnlyList<Supersession> pruned)
    {
        _console.Write(ConsoleLevel.Success, "driver",
            $"Added {package.Describe()} to the driver cache ({package.HardwareIds.Count} card IDs" +
            (package.Removed.Count > 0 ? $"; left out {string.Join(", ", package.Removed)}" : string.Empty) + ").");
        foreach (var (old, by) in pruned)
            _console.Write(ConsoleLevel.Info, "driver", $"Deleted {old.Describe()} from the cache: {by.Describe()} installs for all its cards.");
    }

    private void LogDriver(string message) => _console.Write(ConsoleLevel.Info, "driver", message);

    /// <summary>A console line at every 10 % of a download or unpack.</summary>
    private IProgress<double> StepProgress(string verb)
    {
        var last = -1;
        return new Progress<double>(fraction =>
        {
            var tenth = (int)(fraction * 10);
            if (tenth > last && tenth < 10)
            {
                last = tenth;
                if (tenth > 0)
                    _console.Write(ConsoleLevel.Info, "driver", $"{verb} {tenth * 10} %.");
            }
        });
    }

    private static string VendorName(DriverVendor vendor) => vendor == DriverVendor.Nvidia ? "NVIDIA" : "AMD";

    private static string OtherVendorName(DriverVendor vendor) => vendor == DriverVendor.Nvidia ? "AMD" : "NVIDIA";

    private static string RunnerExe => Environment.ProcessPath ?? Application.ExecutablePath;
}
