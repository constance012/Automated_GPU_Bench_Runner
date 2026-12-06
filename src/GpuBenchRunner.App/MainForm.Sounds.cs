using GpuBenchRunner.App.Audio;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Sounds;

namespace GpuBenchRunner.App;

/// <summary>
/// The Sound row and the alert sounds (<see cref="AlertPlayer"/>): the end of a job and a watchdog abort repeat until
/// the form is clicked (or a key is pressed in it), a temperature warning and the sheet write play once, a Cancel is
/// silent. The output device is matched by name, so the TV is found again behind every card's HDMI audio.
/// </summary>
internal sealed partial class MainForm
{
    private readonly ComboBox _soundDevice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Button _soundTest = new() { Text = "Test", AutoSize = true };
    private readonly CheckBox _soundMuted = new() { Text = "Mute", AutoSize = true, Margin = new Padding(0, 6, 10, 0) };
    private readonly TrackBar _soundVolume = new()
    {
        Minimum = 0,
        Maximum = 100,
        TickFrequency = 10,
        SmallChange = 5,
        LargeChange = 10,
        TickStyle = TickStyle.None,
        AutoSize = false,
        Width = 160,
        Height = 26,
        Margin = new Padding(0, 3, 0, 0),
    };

    private readonly Label _soundVolumeValue = new() { AutoSize = true, Margin = new Padding(0, 6, 10, 0) };
    private readonly Label _soundStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 6, 0, 0) };
    private readonly System.Windows.Forms.Timer _soundTimer = new() { Interval = 1000 };
    private AlertPlayer _alerts = null!; // made in AddSoundRow, once the config is loaded
    private AcknowledgeFilter? _acknowledgeFilter;
    private bool _fillingSoundDevices;
    private int _savedVolume;
    private string? _lastSoundProblem;
    private CancellationTokenSource? _soundTestStop; // set while the Test button plays (and reads Stop)

    private const string TestToolTip = "Play every alert sound in turn (even when muted); press Stop to end it early";

    /// <summary>One entry of the device list: what is saved (a name without the driver part) and what is shown.</summary>
    private sealed record SoundDeviceItem(string Saved, string Text)
    {
        public override string ToString() => Text;
    }

    private void AddSoundRow(TableLayoutPanel table, int rowIndex)
    {
        _alerts = new AlertPlayer(new WasapiSoundOutput(), () => _config.Sounds);
        _alerts.Problem += message => BeginInvoke(() => ReportSoundProblem(message));

        table.Controls.Add(new Label { Text = "Sound", AutoSize = true, Anchor = AnchorStyles.Left }, 0, rowIndex);
        table.Controls.Add(_soundDevice, 1, rowIndex);
        table.Controls.Add(_soundTest, 2, rowIndex);
        var tail = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        tail.Controls.AddRange(
        [
            _soundMuted,
            new Label { Text = "Volume", AutoSize = true, Margin = new Padding(0, 6, 2, 0) },
            _soundVolume,
            _soundVolumeValue,
            _soundStatus,
        ]);
        table.Controls.Add(tail, 3, rowIndex);
        table.SetColumnSpan(tail, 6);

        _soundMuted.Checked = _config.Sounds.Muted;
        _savedVolume = Math.Clamp(_config.Sounds.Volume, 0, 100);
        _soundVolume.Value = _savedVolume;
        ShowVolume();
        // The device list is filled once the form is shown (CheckSoundDevice), so listing devices doesn't delay it.
        _soundDevice.Items.Add(new SoundDeviceItem(_config.Sounds.OutputDevice.Trim(), _config.Sounds.OutputDevice.Trim() is { Length: > 0 } d ? d : "Windows default"));
        _soundDevice.SelectedIndex = 0;
    }

    private void WireSounds()
    {
        _soundDevice.DropDown += (_, _) => FillSoundDevices();
        _soundDevice.SelectedIndexChanged += (_, _) => SaveSoundDevice();
        _soundMuted.CheckedChanged += (_, _) =>
        {
            var muted = _soundMuted.Checked;
            _config.Sounds.Muted = muted;
            if (muted)
                _alerts.Acknowledge();
            SaveLocal($"Sounds {(muted ? "muted" : "on")}.", () => ConfigLoader.SetLocalValue(_userDir, ["sounds", "muted"], muted));
            UpdateSoundStatus();
        };
        _soundVolume.ValueChanged += (_, _) =>
        {
            _config.Sounds.Volume = _soundVolume.Value;
            ShowVolume();
        };
        _soundVolume.MouseUp += (_, _) => SaveVolume();
        _soundVolume.KeyUp += (_, _) => SaveVolume();
        _soundVolume.Leave += (_, _) => SaveVolume();
        _soundTest.Click += async (_, _) => await TestSoundsAsync();
        _soundTimer.Tick += (_, _) => UpdateSoundStatus();

        _toolTip.SetToolTip(_soundDevice,
            "Where the alert sounds play. The TV is kept by name, so it is found again behind the next card's HDMI audio.");
        _toolTip.SetToolTip(_soundTest, TestToolTip);
        _toolTip.SetToolTip(_soundMuted, "No alert sounds");
        _toolTip.SetToolTip(_soundVolume, "Alert volume, on top of Windows' own volume");

        _acknowledgeFilter = new AcknowledgeFilter(this);
        Application.AddMessageFilter(_acknowledgeFilter);
        UpdateSoundStatus();
    }

    /// <summary>Lists Windows' default and the connected playback devices, keeping the chosen one selected.</summary>
    private void FillSoundDevices()
    {
        IReadOnlyList<string> devices;
        string? defaultDevice;
        try
        {
            devices = WasapiSoundOutput.ActiveDevices();
            defaultDevice = WasapiSoundOutput.DefaultDevice();
        }
        catch (Exception ex)
        {
            devices = [];
            defaultDevice = null;
            ReportSoundProblem($"could not list the playback devices: {ex.Message}");
        }

        var chosen = _config.Sounds.OutputDevice.Trim();
        var items = new List<SoundDeviceItem>
        {
            new(string.Empty, defaultDevice is null ? "Windows default" : $"Windows default ({defaultDevice})"),
        };
        items.AddRange(devices.Select(d => new SoundDeviceItem(AudioDeviceNames.WithoutDriver(d), d)));
        if (chosen.Length > 0 && AudioDeviceNames.Find(chosen, devices) is null)
            items.Add(new SoundDeviceItem(chosen, $"{chosen} (not connected)"));

        _fillingSoundDevices = true;
        try
        {
            _soundDevice.Items.Clear();
            _soundDevice.Items.AddRange([.. items]);
            var selected = chosen.Length == 0
                ? 0
                : items.FindIndex(1, i => i.Saved.Equals(chosen, StringComparison.OrdinalIgnoreCase));
            _soundDevice.SelectedIndex = Math.Max(0, selected);
        }
        finally
        {
            _fillingSoundDevices = false;
        }
    }

    private void SaveSoundDevice()
    {
        if (_fillingSoundDevices || _soundDevice.SelectedItem is not SoundDeviceItem item)
            return;
        if (item.Saved.Equals(_config.Sounds.OutputDevice, StringComparison.Ordinal))
            return;

        _config.Sounds.OutputDevice = item.Saved;
        var shown = item.Saved.Length > 0 ? item.Saved : "Windows' default device";
        SaveLocal($"Sounds play on {shown}.", () => ConfigLoader.SetLocalValue(_userDir, ["sounds", "outputDevice"], item.Saved));
        UpdateSoundStatus();
    }

    private void SaveVolume()
    {
        var volume = _soundVolume.Value;
        if (volume == _savedVolume)
            return;
        _savedVolume = volume;
        SaveLocal($"Sound volume set to {volume} %.", () => ConfigLoader.SetLocalValue(_userDir, ["sounds", "volume"], volume));
    }

    private void ShowVolume() => _soundVolumeValue.Text = $"{_soundVolume.Value} %";

    /// <summary>The Test button plays every sound in turn and turns into Stop until they have played.</summary>
    private async Task TestSoundsAsync()
    {
        if (_soundTestStop is not null)
        {
            _soundTestStop.Cancel();
            return;
        }

        SaveVolume();
        _alerts.Acknowledge();
        using var stop = new CancellationTokenSource();
        _soundTestStop = stop;
        _soundTest.Text = "Stop";
        _toolTip.SetToolTip(_soundTest, "Stop the test sounds");
        try
        {
            await _alerts.TestAsync(stop.Token);
        }
        finally
        {
            _soundTestStop = null;
            _soundTest.Text = "Test";
            _toolTip.SetToolTip(_soundTest, TestToolTip);
        }
    }

    /// <summary>
    /// At startup and before a job: warns when the chosen device isn't connected (a card without HDMI audio, or its
    /// audio driver missing). The sounds then play on Windows' default.
    /// </summary>
    private void CheckSoundDevice()
    {
        var chosen = _config.Sounds.OutputDevice.Trim();
        if (_config.Sounds.Muted || chosen.Length == 0)
            return;

        try
        {
            if (AudioDeviceNames.Find(chosen, WasapiSoundOutput.ActiveDevices()) is not null)
                return;
            var fallback = WasapiSoundOutput.DefaultDevice();
            _console.Write(ConsoleLevel.Warning, "sound",
                $"The sound output {chosen} is not connected (this card may have no HDMI audio, or its audio driver is " +
                $"missing). Sounds play on {(fallback is null ? "no device: none is connected" : $"Windows' default, {fallback}")}.");
        }
        catch (Exception ex)
        {
            ReportSoundProblem($"could not list the playback devices: {ex.Message}");
        }
        finally
        {
            FillSoundDevices();
            UpdateSoundStatus();
        }
    }

    /// <summary>The job's sound, repeating until acknowledged; silent for a Cancel.</summary>
    private void PlayJobEndSound(JobResult result)
    {
        _alerts.PlayJobEnd(result);
        if (_alerts.IsRepeating)
            _soundTimer.Start();
        UpdateSoundStatus();
    }

    /// <summary>Called by the message filter on any click or key in the form.</summary>
    private void AcknowledgeSound()
    {
        if (!_alerts.Acknowledge())
            return;
        _console.Write(ConsoleLevel.Info, "sound", "Sound stopped.");
        UpdateSoundStatus();
    }

    private void UpdateSoundStatus()
    {
        if (_alerts.IsRepeating)
        {
            _soundStatus.ForeColor = Color.Firebrick;
            _soundStatus.Text = "Ringing: click anywhere on the form to stop it.";
            return;
        }

        _soundTimer.Stop();
        var chosen = _config.Sounds.OutputDevice.Trim();
        var missing = chosen.Length > 0 && _soundDevice.SelectedItem is SoundDeviceItem item && item.Text.EndsWith("(not connected)", StringComparison.Ordinal);
        _soundStatus.ForeColor = missing && !_config.Sounds.Muted ? Color.Firebrick : SystemColors.GrayText;
        _soundStatus.Text = _config.Sounds.Muted ? "Muted."
            : missing ? $"{chosen} is not connected: sounds play on Windows' default."
            : string.Empty;
    }

    /// <summary>A playback problem as a console warning, once until a different one comes up.</summary>
    private void ReportSoundProblem(string message)
    {
        if (message == _lastSoundProblem)
            return;
        _lastSoundProblem = message;
        _console.Write(ConsoleLevel.Warning, "sound", $"Could not play the alert sound: {message}.");
    }

    private void StopSounds()
    {
        _soundTimer.Stop();
        if (_acknowledgeFilter is not null)
            Application.RemoveMessageFilter(_acknowledgeFilter);
        _alerts.Dispose();
    }

    /// <summary>
    /// Stops a ringing sound on any mouse button or key pressed in the form (child controls and the title bar
    /// included). The message still goes on to the control.
    /// </summary>
    private sealed class AcknowledgeFilter(MainForm form) : IMessageFilter
    {
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int WM_NCRBUTTONDOWN = 0x00A4;

        public bool PreFilterMessage(ref Message m)
        {
            if ((m.Msg is WM_KEYDOWN or WM_SYSKEYDOWN or WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_NCLBUTTONDOWN or WM_NCRBUTTONDOWN) &&
                form._alerts.IsRepeating &&
                (m.HWnd == form.Handle || Control.FromChildHandle(m.HWnd)?.FindForm() == form))
                form.AcknowledgeSound();
            return false;
        }
    }
}
