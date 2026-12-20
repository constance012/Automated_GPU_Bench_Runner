using System.Text.RegularExpressions;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>The two vendors whose drivers the Driver tab installs; Intel (integrated GPUs) is never touched.</summary>
public enum DriverVendor
{
    Nvidia,
    Amd,
}

/// <summary>
/// PCI hardware IDs as a driver package's <c>.inf</c> files and Windows list them, cut to vendor and device
/// (<c>PCI\VEN_10DE&amp;DEV_1B06</c>): a package that lists a card's vendor and device supports it, whatever the board.
/// </summary>
public static partial class HardwareIds
{
    public const string NvidiaVendorId = "10DE";
    public const string AmdVendorId = "1002";

    [GeneratedRegex(@"PCI\\VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PciId();

    /// <summary><c>PCI\VEN_10DE&amp;DEV_1B06&amp;SUBSYS_37511458&amp;REV_A1\4&amp;…</c> → <c>PCI\VEN_10DE&amp;DEV_1B06</c>; null when it is no PCI ID.</summary>
    public static string? Normalize(string? id)
    {
        var match = PciId().Match(id ?? string.Empty);
        return match.Success ? Format(match) : null;
    }

    /// <summary>Every PCI ID in a text (an .inf file's lines), normalized.</summary>
    public static IEnumerable<string> FindAll(string text) => PciId().Matches(text).Select(Format);

    public static DriverVendor? VendorOf(string? hardwareId) =>
        Normalize(hardwareId) is not { } id ? null
        : id.Contains("VEN_" + NvidiaVendorId, StringComparison.Ordinal) ? DriverVendor.Nvidia
        : id.Contains("VEN_" + AmdVendorId, StringComparison.Ordinal) ? DriverVendor.Amd
        : null;

    private static string Format(Match match) =>
        $@"PCI\VEN_{match.Groups[1].Value.ToUpperInvariant()}&DEV_{match.Groups[2].Value.ToUpperInvariant()}";
}
