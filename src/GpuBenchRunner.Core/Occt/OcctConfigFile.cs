using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GpuBenchRunner.Core.Occt;

/// <summary>
/// Prepares OCCT's own <c>OCCT.config.json</c> (next to <c>OCCT.exe</c>, written by OCCT 17.1) before launch, so the
/// runner only has to press START: the stability schedule's first period becomes the VRAM test with the job's
/// duration and memory percentage, and the window gets a fixed size so the button positions are known.
/// </summary>
/// <remarks>
/// Only those keys change; everything else OCCT stores (sensors, skin, language) is kept. OCCT rewrites the file on
/// exit, so it must be edited while OCCT is closed. A missing file is fine: OCCT then starts with its defaults.
/// </remarks>
public static class OcctConfigFile
{
    public const string FileName = "OCCT.config.json";

    /// <summary>Window size the click positions are measured for (OCCT's default 1525x900).</summary>
    public const int WindowWidth = 1525;
    public const int WindowHeight = 900;

    /// <summary>
    /// Writes the VRAM test settings into <paramref name="configPath"/>. Returns false (and changes nothing) when
    /// the file does not exist or has no stability schedule to edit.
    /// </summary>
    public static bool PrepareVramTest(string configPath, TimeSpan duration, int memoryPercent)
    {
        if (!File.Exists(configPath))
            return false;

        if (JsonNode.Parse(File.ReadAllText(configPath)) is not JsonObject root ||
            root["StabilitySchedule"]?["Periods"] is not JsonArray { Count: > 0 } periods ||
            periods[0] is not JsonObject period)
            return false;

        period["TestType"] = "Vram";
        period["IsInfinite"] = false;
        period["Duration"] = duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        if (period["VramConfig"] is not JsonObject vram)
            period["VramConfig"] = vram = new JsonObject();
        vram["MemoryMemUnit"] = "Percent";
        vram["MemoryInPercent"] = Math.Clamp(memoryPercent, 1, 100);

        SetWindow(root, WindowWidth, WindowHeight);
        Save(root, configPath);
        return true;
    }

    /// <summary>
    /// Sets only OCCT's window size (not maximized). Used by the live test to make the hardware bar overflow; the step
    /// itself always uses <see cref="WindowWidth"/> x <see cref="WindowHeight"/>. Returns false when the file is missing.
    /// </summary>
    public static bool SetWindowSize(string configPath, int width, int height)
    {
        if (!File.Exists(configPath) || JsonNode.Parse(File.ReadAllText(configPath)) is not JsonObject root)
            return false;
        SetWindow(root, width, height);
        Save(root, configPath);
        return true;
    }

    private static void SetWindow(JsonObject root, int width, int height)
    {
        root["WindowWidth"] = width;
        root["WindowHeight"] = height;
        root["WindowState"] = 0;
    }

    private static void Save(JsonObject root, string configPath)
    {
        var temp = configPath + ".tmp";
        // Relaxed escaping keeps OCCT's sensor names readable ("+5V" instead of "+5V").
        File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        File.Move(temp, configPath, overwrite: true);
    }
}
