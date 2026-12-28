namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// One unpacked driver package in the cache (<see cref="DriverCache"/>): its folder, vendor, driver version (from its
/// display <c>.inf</c>) and the cards it supports.
/// </summary>
public sealed record DriverPackage
{
    /// <summary>The package's folder under the cache, e.g. <c>nvidia\582.78</c>.</summary>
    public required string Id { get; init; }

    public required DriverVendor Vendor { get; init; }

    /// <summary>The <c>DriverVer</c> version, as Windows reports it once installed (<c>32.0.15.8278</c>).</summary>
    public required string Version { get; init; }

    /// <summary>The version people know: NVIDIA's release number (<c>582.78</c>), otherwise <see cref="Version"/>.</summary>
    public required string DisplayVersion { get; init; }

    public DateOnly? Date { get; init; }

    /// <summary>The file or folder it was added from (a download's or the operator's).</summary>
    public string Source { get; init; } = string.Empty;

    public DateTime AddedUtc { get; init; }

    /// <summary>The installer, relative to the package's folder (<c>setup.exe</c>); empty when there is none (only .inf files).</summary>
    public string Installer { get; init; } = string.Empty;

    /// <summary>
    /// NVIDIA only offers it for Windows 8 (the GeForce 6 and 7 series' 309.08): its installer runs in Windows 8
    /// compatibility mode.
    /// </summary>
    public bool ForWindows8 { get; init; }

    /// <summary>The components left out when it was added (NVIDIA App, GeForce Experience, AMD Gaming Evolved…).</summary>
    public IReadOnlyList<string> Removed { get; init; } = [];

    /// <summary>The cards its display <c>.inf</c> files install for (<c>PCI\VEN_10DE&amp;DEV_1B06</c>), sorted.</summary>
    public required IReadOnlyList<string> HardwareIds { get; init; }

    /// <summary>
    /// How <see cref="HardwareIds"/> was read: 2 = cards the models sections point at an install section that installs
    /// something (not AMD's null-driver ati2mtag_Legacy). Packages read an older way (0: every PCI ID in the file; 1: every
    /// models line) get their list read again when the cache loads.
    /// </summary>
    public int CardListFormat { get; init; }

    public const int CurrentCardListFormat = 2;

    public Version ParsedVersion => System.Version.TryParse(Version, out var v) ? v : new Version(0, 0);

    public bool Supports(string hardwareId) =>
        Drivers.HardwareIds.Normalize(hardwareId) is { } id && HardwareIds.Contains(id, StringComparer.Ordinal);

    public string Describe() => $"{(Vendor == DriverVendor.Nvidia ? "NVIDIA" : "AMD")} {DisplayVersion}";
}

public static class DriverVersions
{
    /// <summary>
    /// NVIDIA's release number from the Windows driver version: the last digit of the third part and the fourth part
    /// (<c>32.0.15.8278</c> → 582.78, <c>21.21.13.4201</c> → 342.01, <c>9.18.13.908</c> → 309.08).
    /// </summary>
    public static string? NvidiaRelease(Version version)
    {
        if (version.Build < 0 || version.Revision < 0)
            return null;
        var digits = $"{version.Build % 10}{version.Revision:D4}";
        return $"{int.Parse(digits[..3], System.Globalization.CultureInfo.InvariantCulture)}.{digits[3..]}";
    }

    public static string Display(DriverVendor vendor, Version version) =>
        vendor == DriverVendor.Nvidia && NvidiaRelease(version) is { } release ? release : version.ToString();

    /// <summary>NVIDIA's release number from the Windows driver version string, or the string itself.</summary>
    public static string Display(DriverVendor? vendor, string? windowsVersion) =>
        vendor is { } v && System.Version.TryParse(windowsVersion, out var parsed) ? Display(v, parsed) : windowsVersion ?? string.Empty;

    /// <summary>Compares two release numbers ("582.78" with "475.14"), numerically part by part.</summary>
    public static int CompareRelease(string a, string b) =>
        System.Version.TryParse(a, out var va) && System.Version.TryParse(b, out var vb)
            ? va.CompareTo(vb)
            : string.CompareOrdinal(a, b);
}
