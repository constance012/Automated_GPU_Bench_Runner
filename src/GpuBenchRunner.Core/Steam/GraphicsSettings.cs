using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace GpuBenchRunner.Core.Steam;

/// <summary>
/// One value of a game's graphics key: a DWORD or QWORD (as a number), binary data (Base64) or a string. The games
/// store nearly everything as DWORDs; Tomb Raider (2013) keeps a few binary values (<c>Brightness</c>).
/// </summary>
public sealed record GraphicsValue(string Name, string Kind, string Data)
{
    public const string DWord = "dword";
    public const string QWord = "qword";
    public const string Binary = "binary";
    public const string Text = "string";

    public static GraphicsValue FromDWord(string name, int value) => new(name, DWord, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

/// <summary>Reads and writes a game's graphics key under <c>HKEY_CURRENT_USER</c>; a fake in tests.</summary>
public interface IGraphicsRegistry
{
    /// <summary>Every value of the key, in the registry's order; empty when the key is missing.</summary>
    IReadOnlyList<GraphicsValue> Read(string key);

    /// <summary>Sets these values (creating the key when missing) and leaves the key's other values alone.</summary>
    void Write(string key, IEnumerable<GraphicsValue> values);
}

public sealed class GraphicsRegistry : IGraphicsRegistry
{
    public IReadOnlyList<GraphicsValue> Read(string key)
    {
        using var reg = Registry.CurrentUser.OpenSubKey(key);
        if (reg is null)
            return [];

        var values = new List<GraphicsValue>();
        foreach (var name in reg.GetValueNames())
        {
            var data = reg.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            var value = reg.GetValueKind(name) switch
            {
                RegistryValueKind.DWord when data is int i => new GraphicsValue(name, GraphicsValue.DWord, i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                RegistryValueKind.QWord when data is long l => new GraphicsValue(name, GraphicsValue.QWord, l.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                RegistryValueKind.Binary when data is byte[] b => new GraphicsValue(name, GraphicsValue.Binary, Convert.ToBase64String(b)),
                RegistryValueKind.String or RegistryValueKind.ExpandString when data is string s => new GraphicsValue(name, GraphicsValue.Text, s),
                _ => null,
            };
            if (value is not null)
                values.Add(value);
        }

        return values;
    }

    public void Write(string key, IEnumerable<GraphicsValue> values)
    {
        using var reg = Registry.CurrentUser.CreateSubKey(key, writable: true);
        foreach (var value in values)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            switch (value.Kind)
            {
                case GraphicsValue.DWord:
                    reg.SetValue(value.Name, int.Parse(value.Data, inv), RegistryValueKind.DWord);
                    break;
                case GraphicsValue.QWord:
                    reg.SetValue(value.Name, long.Parse(value.Data, inv), RegistryValueKind.QWord);
                    break;
                case GraphicsValue.Binary:
                    reg.SetValue(value.Name, Convert.FromBase64String(value.Data), RegistryValueKind.Binary);
                    break;
                case GraphicsValue.Text:
                    reg.SetValue(value.Name, value.Data, RegistryValueKind.String);
                    break;
                default:
                    throw new FormatException($"Unknown registry value kind '{value.Kind}' for {value.Name}.");
            }
        }
    }
}

/// <summary>A game's graphics preset as saved on the bench: its name (the file name's last word) and its values.</summary>
public sealed record GamePreset(string Name, IReadOnlyList<GraphicsValue> Values)
{
    /// <summary>
    /// The values a preset never carries: the resolution (the Game step row's own drop-down sets it), the window's
    /// place and size, and the monitor, adapter and refresh rate, which belong to the PC rather than the preset.
    /// </summary>
    public static bool IsDisplayValue(string name) =>
        name.StartsWith("Window", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("UserWindow", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("AdapterId", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("OutputId", StringComparison.OrdinalIgnoreCase)
        || DisplayNames.Contains(name);

    private static readonly HashSet<string> DisplayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "FullscreenWidth", "FullscreenHeight", "FullscreenRefreshRate", "RefreshRate", "Monitor",
    };

    /// <summary>A preset from a game's graphics key as the game wrote it, without the display values.</summary>
    public static GamePreset FromSettings(string name, IEnumerable<GraphicsValue> settings) =>
        new(name.Trim(), settings.Where(v => !IsDisplayValue(v.Name)).ToList());
}

/// <summary>The resolutions the Game step row offers; 1920x1080 by default.</summary>
public static class GameResolutions
{
    public const string Default = "1920x1080";

    public static IReadOnlyList<string> All { get; } = ["1280x720", "1366x768", "1600x900", "1920x1080", "2560x1440", "3840x2160"];

    /// <summary>"1920x1080" → (1920, 1080); throws on anything else.</summary>
    public static (int Width, int Height) Parse(string text)
    {
        var parts = text.Trim().ToLowerInvariant().Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) && w > 0 && h > 0)
            return (w, h);
        throw new FormatException($"'{text}' is not a resolution such as {Default}.");
    }

    /// <summary>The fullscreen size values all three games read at start.</summary>
    public static IReadOnlyList<GraphicsValue> Values(string resolution)
    {
        var (w, h) = Parse(resolution);
        return [GraphicsValue.FromDWord("FullscreenWidth", w), GraphicsValue.FromDWord("FullscreenHeight", h)];
    }
}

/// <summary>
/// The saved presets of every game, in <c>game-presets.json</c> in the runner's data folder (never in the repo): each
/// game's presets by short name, in the order they were saved.
/// </summary>
public sealed class GamePresetStore
{
    public const string FileName = "game-presets.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public Dictionary<string, List<GamePreset>> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<GamePreset> For(string gameId) =>
        Games.TryGetValue(gameId, out var presets) ? presets : [];

    public GamePreset? Find(string gameId, string? name) =>
        For(gameId).FirstOrDefault(p => p.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds the preset, or replaces the game's preset of the same name in place.</summary>
    public void Save(string gameId, GamePreset preset)
    {
        if (!Games.TryGetValue(gameId, out var presets))
            Games[gameId] = presets = [];
        var index = presets.FindIndex(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
            presets[index] = preset;
        else
            presets.Add(preset);
    }

    public bool Remove(string gameId, string name) =>
        Games.TryGetValue(gameId, out var presets) &&
        presets.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>The store in <paramref name="dataDir"/>; empty when the file is missing.</summary>
    public static GamePresetStore Load(string dataDir)
    {
        var path = Path.Combine(dataDir, FileName);
        if (!File.Exists(path))
            return new GamePresetStore();
        var store = JsonSerializer.Deserialize<GamePresetStore>(File.ReadAllText(path), Json) ?? new GamePresetStore();
        store.Games = new Dictionary<string, List<GamePreset>>(store.Games, StringComparer.OrdinalIgnoreCase);
        return store;
    }

    public void SaveTo(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, FileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, path, overwrite: true);
    }
}
