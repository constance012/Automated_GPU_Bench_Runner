using System.Text.Json;
using System.Text.Json.Serialization;

namespace GpuBenchRunner.Core.Config;

/// <summary>
/// Loads <c>config.local.json</c> when it exists, otherwise <c>config.example.json</c>, from a config folder.
/// </summary>
public static class ConfigLoader
{
    public const string LocalFileName = "config.local.json";
    public const string ExampleFileName = "config.example.json";

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Default config folder: <c>config</c> next to the executable.</summary>
    public static string DefaultConfigDir => Path.Combine(AppContext.BaseDirectory, "config");

    /// <summary>Picks the file to load: local if present, else example.</summary>
    public static string ResolvePath(string configDir)
    {
        var local = Path.Combine(configDir, LocalFileName);
        if (File.Exists(local))
            return local;

        var example = Path.Combine(configDir, ExampleFileName);
        if (File.Exists(example))
            return example;

        throw new FileNotFoundException(
            $"No {LocalFileName} or {ExampleFileName} found in '{configDir}'.", local);
    }

    public static (AppConfig Config, string SourcePath) Load(string? configDir = null)
    {
        var path = ResolvePath(configDir ?? DefaultConfigDir);
        return (LoadFile(path), path);
    }

    public static AppConfig LoadFile(string path)
    {
        var json = File.ReadAllText(path);
        return Parse(json);
    }

    public static AppConfig Parse(string json) =>
        JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
        ?? throw new JsonException("Config file is empty.");

    /// <summary>
    /// Writes <paramref name="config"/> to <c>config.local.json</c> in <paramref name="configDir"/> (the form's exe
    /// paths and folders end up here). Written to a temp file first so a crash never leaves a half-written config.
    /// </summary>
    public static string SaveLocal(AppConfig config, string? configDir = null)
    {
        var dir = configDir ?? DefaultConfigDir;
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, LocalFileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, JsonOptions));
        File.Move(temp, path, overwrite: true);
        return path;
    }
}
