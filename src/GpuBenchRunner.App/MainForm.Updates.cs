using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Drivers;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Updates;

namespace GpuBenchRunner.App;

/// <summary>
/// The Runner updates row: Check for updates asks GitHub for the newest release (or test build), Update shows its
/// changelog and installs it on a yes, Roll back returns to the build before this one. Nothing is checked or
/// downloaded by itself. The files are swapped by a helper while the runner is closed (<see cref="UpdateHelper"/>).
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>No overall time limit: a slow line may take minutes for the 70 MB zip.</summary>
    private static readonly HttpClient UpdateHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly Button _updateCheck = new() { Text = "Check for updates", AutoSize = true, Margin = new Padding(0, 3, 6, 3) };
    private readonly Label _updateCurrent = new() { AutoSize = true, Margin = new Padding(3, 8, 6, 0) };
    private readonly Label _updateStatus = new() { AutoSize = true, Margin = new Padding(3, 8, 6, 0), ForeColor = SystemColors.GrayText };
    private readonly Button _updateInstall = new() { Text = "Update", AutoSize = true, Margin = new Padding(0, 3, 6, 3), Visible = false };
    private readonly Button _updateRollBack = new() { Text = "Roll back", AutoSize = true, Margin = new Padding(0, 3, 8, 3) };
    private readonly CheckBox _updateTests = new() { Text = "Include test builds", AutoSize = true, Margin = new Padding(0, 6, 8, 0) };

    private readonly RunnerFolder _runnerFolder = new(AppContext.BaseDirectory);
    private readonly GitHubReleases _releases = new(UpdateHttp);
    private UpdateOffer? _updateOffer;
    private BuildVersion? _previousBuild;
    private bool _updateBusy;

    private void AddUpdateRow(TableLayoutPanel table, int rowIndex)
    {
        table.Controls.Add(new Label { Text = "Runner updates", AutoSize = true, Anchor = AnchorStyles.Left }, 0, rowIndex);
        var line = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        line.Controls.AddRange([_updateCheck, _updateCurrent, _updateStatus, _updateInstall, _updateRollBack, _updateTests]);
        table.Controls.Add(line, 1, rowIndex);
        table.SetColumnSpan(line, 8);

        _updateCurrent.Text = $"Current: {AppInfo.Build}";
        _updateTests.Checked = _config.Updates.IncludeTestBuilds;
    }

    private void WireUpdates()
    {
        _updateCheck.Click += async (_, _) => await CheckForUpdatesAsync();
        _updateInstall.Click += async (_, _) => await InstallUpdateAsync();
        _updateRollBack.Click += async (_, _) => await RollBackAsync();
        _updateTests.CheckedChanged += (_, _) =>
        {
            var on = _updateTests.Checked;
            _config.Updates.IncludeTestBuilds = on;
            SaveLocal($"Test builds {(on ? "are" : "are not")} offered as updates.",
                () => ConfigLoader.SetLocalValue(_userDir, ["updates", "includeTestBuilds"], on));
            ShowUpdateOffer(null); // found with the other setting
            _updateStatus.Text = string.Empty;
        };
        _toolTip.SetToolTip(_updateCheck, "Ask GitHub for the newest version of the runner; nothing is downloaded yet");
        _toolTip.SetToolTip(_updateInstall, "Show what changed, then download and install the new version if you agree; the runner restarts");
        _toolTip.SetToolTip(_updateTests, "Also offer builds published for testing before their release");
        RefreshPreviousBuild();
    }

    private void RefreshPreviousBuild()
    {
        _previousBuild = _runnerFolder.PreviousVersion();
        _toolTip.SetToolTip(_updateRollBack, _previousBuild is { } previous
            ? $"Go back to {previous}, the version before this one; the runner restarts"
            : "No earlier version is kept yet: each update keeps the one it replaces");
        UpdateUpdateControls();
    }

    /// <summary>
    /// Greyed out while a job, a driver install or another update runs, while a driver install waits for its restart
    /// (the runner's path must not change under it) and in Safe Mode (no network).
    /// </summary>
    private void UpdateUpdateControls()
    {
        var idle = _runner is null && !_driverBusy && !_updateBusy && !WindowsBoot.InSafeMode && DriverInstallState.Load(_userDir) is null;
        _updateCheck.Enabled = _updateInstall.Enabled = _updateTests.Enabled = idle;
        _updateRollBack.Enabled = idle && _previousBuild is not null;
    }

    private void SetUpdateBusy(bool busy)
    {
        _updateBusy = busy;
        UpdateUpdateControls();
        UpdateDriverControls();
        RefreshTargets(); // Start
    }

    private void ShowUpdateOffer(UpdateOffer? offer)
    {
        _updateOffer = offer;
        _updateInstall.Visible = offer is not null;
    }

    private async Task CheckForUpdatesAsync()
    {
        SetUpdateBusy(true);
        ShowUpdateOffer(null);
        ShowUpdate("Asking GitHub…", SystemColors.GrayText);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_appClosing.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var offer = await _releases.CheckAsync(AppInfo.Build, _config.Updates.IncludeTestBuilds, timeout.Token);
            ShowUpdateOffer(offer);
            if (offer is null)
            {
                ShowUpdate("This is the latest version.", Color.ForestGreen);
                _console.Write(ConsoleLevel.Info, "update", $"{AppInfo.Build} is the latest version.");
            }
            else
            {
                ShowUpdate($"New: {offer.Name}", Color.ForestGreen);
                _console.Write(ConsoleLevel.Success, "update", $"{offer.Name} is available; this is {AppInfo.Build}. Press Update to see what changed.");
            }
        }
        catch (Exception ex) when (ex is UpdateException or HttpRequestException or OperationCanceledException or IOException or System.Text.Json.JsonException)
        {
            if (_appClosing.IsCancellationRequested)
                return;
            ShowUpdate("Check failed: see the console.", Color.Firebrick);
            _console.Write(ConsoleLevel.Warning, "update", $"Could not check for updates: {(ex is OperationCanceledException ? "GitHub did not answer within 30 seconds." : ex.Message)}");
        }
        finally
        {
            if (!IsDisposed)
                SetUpdateBusy(false);
        }
    }

    private async Task InstallUpdateAsync()
    {
        if (_updateOffer is not { } offer)
            return;
        if (!_runnerFolder.CanUpdate)
        {
            _console.Write(ConsoleLevel.Warning, "update", "This runner was started from its source code, not from a release zip, so it can't replace itself.");
            return;
        }

        using (var dialog = new ChangelogDialog(offer, AppInfo.Build))
        {
            if (dialog.ShowDialog(this) != DialogResult.Yes)
            {
                _console.Write(ConsoleLevel.Info, "update", "Not updated: nothing was downloaded.");
                return;
            }
        }

        if (!ConfirmDiscardPending("update the runner"))
            return;

        SetUpdateBusy(true);
        var closing = false;
        try
        {
            _console.Write(ConsoleLevel.Info, "update", $"Downloading {offer.Name} ({offer.Release.ZipSize / 1_000_000.0:0} MB).");
            var progress = new Progress<double>(done =>
            {
                if (_updateBusy)
                    ShowUpdate($"Downloading: {done:0 %}", SystemColors.GrayText);
            });
            await Task.Run(() => _releases.DownloadAsync(offer.Release, _runnerFolder.Zip, progress, _appClosing.Token));
            _console.Write(ConsoleLevel.Info, "update", "Downloaded, and its SHA-256 matches the one on GitHub. Unpacking.");
            var build = await Task.Run(() => _runnerFolder.Unpack(offer));
            if (build.Commit is { } commit && !commit.Equals(offer.Commit, StringComparison.OrdinalIgnoreCase))
                _console.Write(ConsoleLevel.Warning, "update", $"The zip holds {build}, but its release points at commit {offer.Commit[..7]}.");
            closing = await HandOverAsync(new UpdatePlan(UpdateKind.Update, _runnerFolder.Folder, Environment.ProcessId, AppInfo.Build.ToString(), build.ToString()));
        }
        catch (Exception ex) when (ex is UpdateException or HttpRequestException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowUpdate("Update failed: see the console.", Color.Firebrick);
            _console.Write(ConsoleLevel.Error, "update", $"The update stopped, and {AppInfo.Build} is unchanged: {ex.Message}");
            _runnerFolder.TryClean();
        }
        catch (OperationCanceledException)
        {
            return; // app closing
        }
        finally
        {
            if (!closing && !IsDisposed)
                SetUpdateBusy(false);
        }
    }

    private async Task RollBackAsync()
    {
        if (_previousBuild is not { } previous || !_runnerFolder.CanUpdate)
            return;
        var nl = Environment.NewLine;
        var answer = MessageBox.Show(this,
            $"Go back from {AppInfo.Build} to {previous}?{nl}{nl}The runner closes and opens again. Your settings stay. " +
            "The version you leave isn't kept, but Check for updates offers it again.",
            "GpuBenchRunner: roll back", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes || !ConfirmDiscardPending("roll back the runner"))
            return;

        SetUpdateBusy(true);
        var closing = false;
        try
        {
            closing = await HandOverAsync(new UpdatePlan(UpdateKind.RollBack, _runnerFolder.Folder, Environment.ProcessId, AppInfo.Build.ToString(), previous.ToString()));
        }
        catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowUpdate("Roll back failed: see the console.", Color.Firebrick);
            _console.Write(ConsoleLevel.Error, "update", $"Could not roll back, and {AppInfo.Build} is unchanged: {ex.Message}");
            _runnerFolder.TryClean();
        }
        catch (OperationCanceledException)
        {
            return; // app closing
        }
        finally
        {
            if (!closing && !IsDisposed)
                SetUpdateBusy(false);
        }
    }

    /// <summary>Starts the helper and closes this runner; true when the form is closing.</summary>
    private async Task<bool> HandOverAsync(UpdatePlan plan)
    {
        // A sheet write still running would keep the form open, and the helper waits only a minute.
        while (_sheetBusy)
            await Task.Delay(200, _appClosing.Token);
        ShowUpdate("Restarting…", SystemColors.GrayText);
        _console.Write(ConsoleLevel.Info, "update", $"The runner closes now and opens again as {plan.To}.");
        await Task.Run(plan.Start);
        Close();
        return IsDisposed || _appClosing.IsCancellationRequested;
    }

    /// <summary>
    /// After an update or a roll back (or one that failed): waits for the helper to finish, shows how it went and
    /// deletes the <c>update</c> folder. A folder without a helper is an interrupted download.
    /// </summary>
    private async Task FinishUpdateAsync()
    {
        if (!Directory.Exists(_runnerFolder.Update))
            return;

        SetUpdateBusy(true);
        try
        {
            if (File.Exists(_runnerFolder.HelperExe))
            {
                var deadline = DateTime.UtcNow.AddSeconds(75);
                UpdateResult? result;
                while ((result = UpdateResult.Load(_runnerFolder)) is null && DateTime.UtcNow < deadline)
                    await Task.Delay(500, _appClosing.Token);
                if (result is not null)
                {
                    _console.Write(result.Succeeded ? ConsoleLevel.Success : ConsoleLevel.Error, "update", result.Message);
                    ShowUpdate(result.Succeeded ? "Updated." : "Not updated: see the console.", result.Succeeded ? Color.ForestGreen : Color.Firebrick);
                }
            }

            for (var i = 0; i < 20 && !_runnerFolder.TryClean(); i++)
                await Task.Delay(500, _appClosing.Token); // the helper is still closing
        }
        catch (OperationCanceledException)
        {
            return; // app closing
        }

        RefreshPreviousBuild();
        SetUpdateBusy(false);
    }

    private void ShowUpdate(string text, Color color)
    {
        _updateStatus.Text = text;
        _updateStatus.ForeColor = color;
    }
}
