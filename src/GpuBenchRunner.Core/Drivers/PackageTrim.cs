using System.Text;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// Leaves the extras out of an unpacked package before it is cached, so its installer only finds what the bench wants:
/// NVIDIA's display driver, HD Audio and PhysX (plus what the installer itself needs, NVIDIA Control Panel included),
/// without NVIDIA App, GeForce Experience, its telemetry and its recording tools; AMD's driver, HD Audio and its
/// settings app (Catalyst Control Center, Radeon Settings, Adrenalin), without AMD Gaming Evolved.
/// </summary>
public static class PackageTrim
{
    /// <summary>
    /// NVIDIA's component folders left out (seen in 342.01 and 582.78; others from older and newer packages). Everything
    /// else stays, so a folder the installer needs is never lost.
    /// </summary>
    public static readonly IReadOnlyList<string> NvidiaRemoved =
    [
        "NvApp", "NvApp.MessageBus", "NvBackend", "NvTelemetry", "ShadowPlay", "FrameViewSDK", "NvVAD",
        "GFExperience", "GFExperience.NvStreamSrv", "GfExperienceService", "LEDVisualizer", "Network.Service",
        "Update.Core", "Display.Update", "ShieldWirelessController", "NV3DVision", "NV3DVisionUSB.Driver",
        "NvModuleTracker", "NvCamera", "NvAbHub", "Ansel", "NvBroadcast.Container",
    ];

    /// <summary>
    /// setup.cfg's manifest lists NVIDIA App's licence files (582.78: <c>&lt;file name="${{EulaHtmlFile}}"/&gt;</c>, which
    /// points into <c>NvApp</c>); with that folder gone the installer would refuse to start, so those lines go too.
    /// </summary>
    private static readonly string[] NvidiaAppFiles = ["${{EulaHtmlFile}}", "${{FunctionalConsentFile}}", "${{PrivacyPolicyFile}}"];

    /// <summary>AMD Gaming Evolved (Raptr), bundled with Catalyst 13–15 under <c>Packages\Apps</c>.</summary>
    private static readonly string[] AmdRemovedPatterns = ["Raptr*", "*Gaming Evolved*", "*GamingEvolved*"];

    /// <summary>Removes the extras from the package at <paramref name="root"/>; the names of what was removed.</summary>
    public static IReadOnlyList<string> Apply(DriverVendor vendor, string root) =>
        vendor == DriverVendor.Nvidia ? ApplyNvidia(root) : ApplyAmd(root);

    private static List<string> ApplyNvidia(string root)
    {
        var removed = new List<string>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(dir);
            if (NvidiaRemoved.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                Directory.Delete(dir, recursive: true);
                removed.Add(name);
            }
        }

        var cfg = Path.Combine(root, "setup.cfg");
        if (File.Exists(cfg) && removed.Count > 0)
        {
            var bytes = File.ReadAllBytes(cfg);
            var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var text = Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            var edited = WithoutNvidiaAppFiles(text);
            if (edited != text)
                File.WriteAllBytes(cfg, [.. (bom ? Encoding.UTF8.GetPreamble() : []), .. Encoding.UTF8.GetBytes(edited)]);
        }

        return removed;
    }

    /// <summary>setup.cfg without its manifest's lines for NVIDIA App's licence files; every other line untouched.</summary>
    internal static string WithoutNvidiaAppFiles(string setupCfg)
    {
        var lines = setupCfg.Split('\n');
        var kept = lines.Where(line =>
            !(line.TrimStart().StartsWith("<file ", StringComparison.OrdinalIgnoreCase) &&
              NvidiaAppFiles.Any(f => line.Contains(f, StringComparison.Ordinal))));
        return string.Join('\n', kept);
    }

    private static List<string> ApplyAmd(string root)
    {
        var removed = new List<string>();
        foreach (var pattern in AmdRemovedPatterns)
        {
            foreach (var dir in Directory.EnumerateDirectories(root, pattern, SearchOption.AllDirectories).ToList())
            {
                if (!Directory.Exists(dir))
                    continue;
                Directory.Delete(dir, recursive: true);
                removed.Add(Path.GetRelativePath(root, dir));
            }
        }

        return removed;
    }
}
