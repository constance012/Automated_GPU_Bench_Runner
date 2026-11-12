using System.Text.Json;

namespace GpuBenchRunner.Core.Config;

/// <summary>
/// Values typed into the job form on earlier runs, offered as autofill suggestions (most recent first).
/// Stored as <c>form-history.json</c> in <see cref="AppPaths.UserDataDir"/>, never committed.
/// </summary>
public sealed class FormHistory
{
    public const string FileName = "form-history.json";
    public const int MaxEntriesPerField = 50;

    public List<string> Brands { get; set; } = [];

    public List<string> Models { get; set; } = [];

    public List<string> Variants { get; set; } = [];

    public List<string> Suffixes { get; set; } = [];

    /// <summary>Moves <paramref name="value"/> to the front of <paramref name="list"/> (case-insensitive), trimming the list.</summary>
    public static void Remember(List<string> list, string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return;

        list.RemoveAll(v => v.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, trimmed);
        if (list.Count > MaxEntriesPerField)
            list.RemoveRange(MaxEntriesPerField, list.Count - MaxEntriesPerField);
    }

    public static FormHistory Load(string configDir)
    {
        var path = Path.Combine(configDir, FileName);
        if (!File.Exists(path))
            return new FormHistory();

        try
        {
            return JsonSerializer.Deserialize<FormHistory>(File.ReadAllText(path), ConfigLoader.JsonOptions) ?? new FormHistory();
        }
        catch (JsonException)
        {
            return new FormHistory();
        }
    }

    public void Save(string configDir)
    {
        Directory.CreateDirectory(configDir);
        File.WriteAllText(Path.Combine(configDir, FileName), JsonSerializer.Serialize(this, ConfigLoader.JsonOptions));
    }
}
