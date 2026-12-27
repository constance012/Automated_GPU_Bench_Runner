using Microsoft.Win32;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// Keeps Windows from fetching drivers by itself, set before DDU runs. Two switches, since Windows fetches them two ways:
/// <c>SearchOrderConfig</c> = 0 when a device is found, and the policy "Do not include drivers with Windows Updates"
/// (<c>ExcludeWUDriversInQualityUpdate</c> = 1) for Windows Update's own scans, which don't look at the first. DDU's
/// <c>-PreventWinUpdate</c> only sets the first, and only after its cleaning has made Windows look for devices again.
/// They apply to every device's driver and stay set, so a card swapped in later isn't given Windows Update's driver.
/// </summary>
public static class WindowsDriverUpdates
{
    internal static readonly IReadOnlyList<(string Key, string Name, int Value)> Switches =
    [
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching", "SearchOrderConfig", 0),
        (@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1),
    ];

    /// <summary>Sets both switches; true when one wasn't set yet.</summary>
    public static bool Block() => Block(Registry.LocalMachine);

    internal static bool Block(RegistryKey root)
    {
        var changed = false;
        foreach (var (path, name, value) in Switches)
        {
            using var key = root.CreateSubKey(path, writable: true);
            if (key.GetValue(name) is int current && current == value)
                continue;
            key.SetValue(name, value, RegistryValueKind.DWord);
            changed = true;
        }

        return changed;
    }
}
