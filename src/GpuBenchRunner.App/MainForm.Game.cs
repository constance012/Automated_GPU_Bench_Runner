using GpuBenchRunner.Core.Afterburner;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Steam;
using GpuBenchRunner.Core.Steps;

namespace GpuBenchRunner.App;

/// <summary>
/// The Game step's options line: the game (one not installed is marked), its saved graphics presets with Save preset
/// and Delete, and the resolution. A preset is saved from what the game wrote to its registry key, so it is set in the
/// game first; the step writes it back, with the resolution, before starting the game.
/// </summary>
internal sealed partial class MainForm
{
    private const string GameKey = "game";
    private const string PresetKey = "preset";
    private const string ResolutionKey = "resolution";

    private readonly ComboBox _gameBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly ComboBox _presetBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    private readonly ComboBox _resolutionBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
    private readonly Button _savePreset = new() { Text = "Save preset…", AutoSize = true };
    private readonly Button _deletePreset = new() { Text = "Delete", AutoSize = true };
    private GamePresetStore _presets = new();
    private StepConfig? _gameStep;
    private bool _fillingGame;

    /// <summary>One game in the drop-down.</summary>
    private sealed record GameItem(SteamGame Game, bool Installed)
    {
        public override string ToString() => Installed ? Game.DisplayName : $"{Game.DisplayName} (not installed)";
    }

    private Control BuildGameOptions(StepConfig game)
    {
        _gameStep = game;
        if (string.IsNullOrWhiteSpace(game.ExePath) && SteamLibrary.FindSteamExe() is { } steam)
            game.ExePath = steam; // shown in the row, saved only when edited

        try
        {
            _presets = GamePresetStore.Load(_userDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _console.Write(ConsoleLevel.Error, "game", $"Could not read {GamePresetStore.FileName}: {ex.Message}");
        }

        _resolutionBox.Items.AddRange([.. GameResolutions.All]);
        var resolution = game.GetOption(ResolutionKey, GameResolutions.Default);
        _resolutionBox.SelectedIndex = Math.Max(0, GameResolutions.All.ToList().FindIndex(r => r.Equals(resolution, StringComparison.OrdinalIgnoreCase)));

        FillGames();
        _gameBox.SelectedIndexChanged += (_, _) =>
        {
            if (_fillingGame || SelectedGame() is not { } selected)
                return;
            SaveGameOption(GameKey, selected.Id, $"Game set to {selected.DisplayName}.");
            FillPresets();
        };
        _presetBox.SelectedIndexChanged += (_, _) =>
        {
            if (!_fillingGame && _presetBox.SelectedItem is string preset)
                SaveGameOption(PresetKey, preset, $"Graphics preset set to {preset}.");
            _deletePreset.Enabled = _presetBox.SelectedItem is string;
        };
        _resolutionBox.SelectedIndexChanged += (_, _) =>
            SaveGameOption(ResolutionKey, _resolutionBox.Text, $"Game resolution set to {_resolutionBox.Text}.");
        _savePreset.Click += (_, _) => SavePreset();
        _deletePreset.Click += (_, _) => DeletePreset();

        _toolTip.SetToolTip(_presetBox, "The graphics preset written into the game's settings before it starts; its name ends the file name");
        _toolTip.SetToolTip(_savePreset, "Save the game's current graphics settings (set them in the game first, then quit it) as a preset");
        _toolTip.SetToolTip(_deletePreset, "Delete the chosen preset");
        _toolTip.SetToolTip(_resolutionBox, "The game's fullscreen resolution");

        var panel = OptionsPanel();
        panel.Controls.AddRange(
        [
            OptionLabel("Game"), _gameBox,
            OptionLabel("Preset"), _presetBox, _savePreset, _deletePreset,
            OptionLabel("Resolution"), _resolutionBox,
            new Label
            {
                Text = "Steam goes offline; run the benchmark, take the Afterburner screenshot, quit the game.",
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(12, 6, 0, 0),
            },
        ]);
        return panel;

        static Label OptionLabel(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 6, 2, 0) };
    }

    private SteamGame? SelectedGame() => (_gameBox.SelectedItem as GameItem)?.Game;

    private void FillGames()
    {
        var steamDir = Path.GetDirectoryName(_gameStep?.ExePath ?? string.Empty);
        var chosen = SteamGames.Find(_gameStep?.GetOption(GameKey, string.Empty)) ?? SteamGames.RiseOfTheTombRaider;
        _fillingGame = true;
        try
        {
            _gameBox.Items.Clear();
            foreach (var game in SteamGames.All)
                _gameBox.Items.Add(new GameItem(game, !string.IsNullOrEmpty(steamDir) && SteamLibrary.FindGameExe(steamDir, game) is not null));
            _gameBox.SelectedIndex = SteamGames.All.ToList().IndexOf(chosen);
        }
        finally
        {
            _fillingGame = false;
        }

        if (_gameStep is not null && !_gameStep.GetOption(GameKey, string.Empty).Equals(chosen.Id, StringComparison.OrdinalIgnoreCase))
            _gameStep.Options[GameKey] = chosen.Id;
        FillPresets();
    }

    /// <summary>The selected game's saved presets, keeping the chosen one; none saved leaves the preset empty.</summary>
    private void FillPresets(string? select = null)
    {
        if (_gameStep is null || SelectedGame() is not { } game)
            return;

        var names = _presets.For(game.Id).Select(p => p.Name).ToList();
        var wanted = select ?? _gameStep.GetOption(PresetKey, string.Empty);
        _fillingGame = true;
        try
        {
            _presetBox.Items.Clear();
            _presetBox.Items.AddRange([.. names]);
            var index = names.FindIndex(n => n.Equals(wanted, StringComparison.OrdinalIgnoreCase));
            _presetBox.SelectedIndex = index >= 0 ? index : names.Count > 0 ? 0 : -1;
        }
        finally
        {
            _fillingGame = false;
        }

        var preset = _presetBox.SelectedItem as string ?? string.Empty;
        _deletePreset.Enabled = preset.Length > 0;
        if (!preset.Equals(_gameStep.GetOption(PresetKey, string.Empty), StringComparison.Ordinal))
            SaveGameOption(PresetKey, preset, preset.Length > 0 ? $"Graphics preset set to {preset}." : null);
        else
            RefreshTargets();
    }

    private void SaveGameOption(string key, string value, string? message)
    {
        if (_gameStep is null)
            return;
        _gameStep.Options[key] = value;
        var options = new System.Text.Json.Nodes.JsonObject();
        foreach (var (k, v) in _gameStep.Options)
            options[k] = v;
        var id = _gameStep.Id;
        if (message is null)
            ConfigLoaderSilently(() => ConfigLoader.SetLocalStepValue(_userDir, id, "options", options));
        else
            SaveLocal(message, () => ConfigLoader.SetLocalStepValue(_userDir, id, "options", options));
        RefreshTargets();
    }

    private void ConfigLoaderSilently(Func<string> write)
    {
        try
        {
            write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _console.Write(ConsoleLevel.Error, "app", $"Could not save {ConfigLoader.LocalFileName}: {ex.Message}");
        }
    }

    /// <summary>Saves the game's graphics settings as they are in its registry key, under a name the operator picks.</summary>
    private void SavePreset()
    {
        if (SelectedGame() is not { } game)
            return;

        var settings = new GraphicsRegistry().Read(game.GraphicsKey);
        if (settings.Count == 0)
        {
            _console.Write(ConsoleLevel.Warning, "game",
                $"{game.DisplayName} has no graphics settings yet: start it once from Steam, set its preset, then quit it and save again.");
            return;
        }

        var name = PresetNameDialog.Ask(this, game, _presetBox.SelectedItem as string);
        if (string.IsNullOrWhiteSpace(name))
            return;

        var preset = GamePreset.FromSettings(name, settings);
        _presets.Save(game.Id, preset);
        try
        {
            _presets.SaveTo(_userDir);
            _console.Write(ConsoleLevel.Success, "game",
                $"Saved {game.DisplayName}'s current graphics settings as preset {preset.Name} ({preset.Values.Count} settings, resolution left out).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _console.Write(ConsoleLevel.Error, "game", $"Could not save {GamePresetStore.FileName}: {ex.Message}");
        }

        FillPresets(preset.Name);
    }

    private void DeletePreset()
    {
        if (SelectedGame() is not { } game || _presetBox.SelectedItem is not string name)
            return;
        if (MessageBox.Show(this, $"Delete {game.DisplayName}'s preset {name}?", "GpuBenchRunner",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        _presets.Remove(game.Id, name);
        try
        {
            _presets.SaveTo(_userDir);
            _console.Write(ConsoleLevel.Info, "game", $"Deleted {game.DisplayName}'s preset {name}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _console.Write(ConsoleLevel.Error, "game", $"Could not save {GamePresetStore.FileName}: {ex.Message}");
        }

        FillPresets();
    }

    private IBenchmarkStep CreateGameStep(StepConfig config)
    {
        var game = SteamGames.Find(config.GetOption(GameKey, string.Empty))
                   ?? throw new InvalidOperationException("Choose a game for the Game step.");
        var preset = _presets.Find(game.Id, config.GetOption(PresetKey, string.Empty))
                     ?? throw new InvalidOperationException($"{game.DisplayName} has no preset named {config.GetOption(PresetKey, "(none)")}.");
        var afterburner = AfterburnerService().FindExePath() is { } exe ? Core.Afterburner.AfterburnerService.ConfigPathFor(exe) : null;
        return new GameStep(new GameStepSettings(game, preset, config.GetOption(ResolutionKey, GameResolutions.Default), _userDir, afterburner));
    }

    /// <summary>After a job that ran the Game step: Steam stays offline until Go Online.</summary>
    private void ReportSteamOffline(JobResult result)
    {
        if (result.Steps.TryGetValue("game", out var game) && game != StepResult.NotRun)
            _console.Write(ConsoleLevel.Info, "game", "Steam was left in offline mode for the game benchmark: Go Online in Steam's Steam menu brings it back.");
    }

    /// <summary>Asks for a preset's name, offering the names the games' own presets use.</summary>
    private static class PresetNameDialog
    {
        private static readonly string[] Suggestions = ["Lowest", "Low", "Medium", "High", "Very High", "Highest", "Ultra", "Ultimate"];

        public static string? Ask(IWin32Window owner, SteamGame game, string? current)
        {
            using var form = new Form
            {
                Text = $"Save {game.DisplayName} preset",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12),
            };
            var note = new Label
            {
                Text = $"Saves {game.DisplayName}'s graphics settings as they are now (set the preset in the game, then quit it).{Environment.NewLine}" +
                       "The name ends the screenshot's file name, e.g. …_RotTR_Benchmark_High.png. The resolution is not part of it.",
                AutoSize = true,
                MaximumSize = new Size(460, 0),
                Margin = new Padding(0, 0, 0, 8),
            };
            var name = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 200 };
            name.Items.AddRange(Suggestions);
            name.Text = current ?? "High";
            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange([cancel, ok]);
            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
            layout.Controls.Add(note);
            layout.Controls.Add(name);
            layout.Controls.Add(buttons);
            form.Controls.Add(layout);
            form.AcceptButton = ok;
            form.CancelButton = cancel;

            return form.ShowDialog(owner) == DialogResult.OK ? name.Text.Trim() : null;
        }
    }
}
