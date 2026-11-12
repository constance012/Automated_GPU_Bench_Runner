using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace GpuBenchRunner.Core.Config;

/// <summary>
/// Loads the config from a config folder: <c>config.example.json</c> holds the defaults and
/// <c>config.local.json</c>, when present, is laid over it. The local file only holds what this PC changes (exe paths,
/// folders, options picked in the form), so new defaults in the example (e.g. FurMark's arguments) still apply.
/// </summary>
/// <remarks>
/// Layering: objects merge key by key; <c>steps</c> merge by <c>id</c> (a local step only needs the keys it changes;
/// an unknown id is added); any other value in the local file replaces the example's.
/// </remarks>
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

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Default config folder: <c>config</c> next to the executable.</summary>
    public static string DefaultConfigDir => Path.Combine(AppContext.BaseDirectory, "config");

    /// <summary>
    /// Loads the example with the local file laid over it. <c>SourcePath</c> names the file(s) used, for the console.
    /// </summary>
    public static (AppConfig Config, string SourcePath) Load(string? configDir = null)
    {
        var dir = configDir ?? DefaultConfigDir;
        var examplePath = Path.Combine(dir, ExampleFileName);
        var localPath = Path.Combine(dir, LocalFileName);
        var hasExample = File.Exists(examplePath);
        var hasLocal = File.Exists(localPath);

        if (!hasExample && !hasLocal)
            throw new FileNotFoundException($"No {ExampleFileName} or {LocalFileName} found in '{dir}'.", examplePath);

        var merged = hasExample ? ParseObject(File.ReadAllText(examplePath), examplePath) : new JsonObject();
        if (hasLocal)
            Merge(merged, ParseObject(File.ReadAllText(localPath), localPath));

        var config = merged.Deserialize<AppConfig>(JsonOptions) ?? throw new JsonException("Config is empty.");
        var source = hasExample && hasLocal ? $"{examplePath} + {LocalFileName}" : hasLocal ? localPath : examplePath;
        return (config, source);
    }

    /// <summary>Loads one file on its own, without layering.</summary>
    public static AppConfig LoadFile(string path) => Parse(File.ReadAllText(path));

    public static AppConfig Parse(string json) =>
        JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
        ?? throw new JsonException("Config file is empty.");

    /// <summary>
    /// Sets one key of one step in <c>config.local.json</c> (creating the file or the step entry when needed) and
    /// leaves every other key in the file alone. Returns the file's path.
    /// </summary>
    public static string SetLocalStepValue(string configDir, string stepId, string key, JsonNode? value) =>
        EditLocal(configDir, root =>
        {
            if (root["steps"] is not JsonArray steps)
                root["steps"] = steps = [];

            var step = steps.OfType<JsonObject>().FirstOrDefault(s => IdOf(s) == stepId.ToLowerInvariant());
            if (step is null)
                steps.Add(step = new JsonObject { ["id"] = stepId });

            step[key] = value;
        });

    /// <summary>Sets a value in <c>config.local.json</c> by path, e.g. <c>["teraBox", "clientExePath"]</c>.</summary>
    public static string SetLocalValue(string configDir, IReadOnlyList<string> path, JsonNode? value) =>
        EditLocal(configDir, root =>
        {
            var node = root;
            foreach (var part in path.Take(path.Count - 1))
            {
                if (node[part] is not JsonObject child)
                    node[part] = child = new JsonObject();
                node = child;
            }

            node[path[^1]] = value;
        });

    internal static void Merge(JsonObject target, JsonObject overlay)
    {
        foreach (var (key, value) in overlay.ToList())
        {
            var targetKey = target.Select(p => p.Key).FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? key;

            if (targetKey.Equals("steps", StringComparison.OrdinalIgnoreCase) &&
                target[targetKey] is JsonArray baseSteps && value is JsonArray overlaySteps)
            {
                MergeSteps(baseSteps, overlaySteps);
            }
            else if (target[targetKey] is JsonObject baseObject && value is JsonObject overlayObject)
            {
                Merge(baseObject, overlayObject);
            }
            else
            {
                target[targetKey] = value?.DeepClone();
            }
        }
    }

    private static void MergeSteps(JsonArray baseSteps, JsonArray overlaySteps)
    {
        foreach (var overlayStep in overlaySteps.OfType<JsonObject>())
        {
            var id = IdOf(overlayStep);
            var match = id is null ? null : baseSteps.OfType<JsonObject>().FirstOrDefault(s => IdOf(s) == id);
            if (match is null)
                baseSteps.Add(overlayStep.DeepClone());
            else
                Merge(match, overlayStep);
        }
    }

    private static string? IdOf(JsonObject step) =>
        step.FirstOrDefault(p => p.Key.Equals("id", StringComparison.OrdinalIgnoreCase)).Value?.GetValue<string>().ToLowerInvariant();

    private static string EditLocal(string configDir, Action<JsonObject> edit)
    {
        Directory.CreateDirectory(configDir);
        var path = Path.Combine(configDir, LocalFileName);
        var root = File.Exists(path) ? ParseObject(File.ReadAllText(path), path) : new JsonObject();

        edit(root);

        // Temp file first so a crash never leaves a half-written config.
        var temp = path + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
        return path;
    }

    private static JsonObject ParseObject(string json, string path) =>
        JsonNode.Parse(json, documentOptions: DocumentOptions) as JsonObject
        ?? throw new JsonException($"{path} is not a JSON object.");
}
