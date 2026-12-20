using System.Management;
using Microsoft.Win32;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>A display adapter as Windows sees it; after DDU a card is "Microsoft Basic Display Adapter" with its PCI ID kept.</summary>
public sealed record DisplayAdapter(string Name, string PnpDeviceId, string? DriverVersion)
{
    public string? HardwareId => HardwareIds.Normalize(PnpDeviceId);

    public DriverVendor? Vendor => HardwareIds.VendorOf(PnpDeviceId);

    /// <summary>True while Windows' own basic driver runs it (no vendor driver installed).</summary>
    public bool OnBasicDriver => Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase);

    /// <summary>The installed driver's version as people know it (NVIDIA's 582.78), or empty.</summary>
    public string DisplayDriverVersion => OnBasicDriver ? string.Empty : DriverVersions.Display(Vendor, DriverVersion);
}

/// <summary>
/// Windows' display adapters (WMI), which display drivers are installed (the display class's registry keys, also for
/// cards no longer in the PC) and whether Windows signs in by itself.
/// </summary>
public static class DisplayAdapters
{
    private const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const string WinlogonKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";

    public static IReadOnlyList<DisplayAdapter> Read()
    {
        using var searcher = new ManagementObjectSearcher("SELECT Name, PNPDeviceID, DriverVersion FROM Win32_VideoController");
        using var results = searcher.Get();
        return results.Cast<ManagementObject>()
            .Select(o => new DisplayAdapter((o["Name"] as string ?? string.Empty).Trim(), o["PNPDeviceID"] as string ?? string.Empty, o["DriverVersion"] as string))
            .ToList();
    }

    /// <summary>
    /// The card the Driver tab works on: the first NVIDIA or AMD adapter that isn't one of GPU-Z's integrated GPUs (an
    /// AMD APU's graphics share AMD's vendor ID).
    /// </summary>
    public static DisplayAdapter? Card(IReadOnlyList<DisplayAdapter> adapters, IReadOnlyCollection<string> integratedNames) =>
        adapters.FirstOrDefault(a => a.Vendor is not null && !integratedNames.Any(n => a.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The vendors whose display drivers Windows has installed, read from the display class (cards gone included).</summary>
    public static IReadOnlyList<DriverVendor> InstalledDriverVendors()
    {
        using var key = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
        if (key is null)
            return [];
        var vendors = new HashSet<DriverVendor>();
        foreach (var name in key.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
        {
            try
            {
                using var sub = key.OpenSubKey(name);
                if (VendorOfProvider(sub?.GetValue("ProviderName") as string) is { } vendor)
                    vendors.Add(vendor);
            }
            catch (System.Security.SecurityException)
            {
                // A key we may not read (Properties); skip it.
            }
        }

        return [.. vendors.Order()];
    }

    /// <summary>"NVIDIA", "Advanced Micro Devices, Inc.", "ATI Technologies Inc." → the vendor; Intel and Microsoft → null.</summary>
    internal static DriverVendor? VendorOfProvider(string? provider) =>
        provider is null ? null
        : provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? DriverVendor.Nvidia
        : provider.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) ||
          provider.StartsWith("ATI", StringComparison.OrdinalIgnoreCase) ||
          provider.StartsWith("AMD", StringComparison.OrdinalIgnoreCase) ? DriverVendor.Amd
        : null;

    /// <summary>Whether Windows signs in by itself (Autologon sets <c>AutoAdminLogon</c> to 1); the password is never read.</summary>
    public static bool AutoSignInOn()
    {
        using var key = Registry.LocalMachine.OpenSubKey(WinlogonKey);
        return key?.GetValue("AutoAdminLogon") is string value && value.Trim() == "1";
    }
}
