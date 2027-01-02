namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// Whether DDU has anything to remove before an install. Windows keeps a copy of every installed third-party driver's
/// .inf as <c>oem&lt;n&gt;.inf</c> in <c>C:\Windows\INF</c>, also for cards no longer in the PC, and DDU deletes them.
/// </summary>
public static class InstalledDrivers
{
    public static string InfFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");

    /// <summary>
    /// True when the card runs its vendor's driver, or runs on Windows' basic one while that vendor's driver for another
    /// card is still installed (a swap to a card the old driver doesn't support).
    /// </summary>
    public static bool ToRemoveFor(DisplayAdapter adapter) => ToRemoveFor(adapter, InfFolder);

    internal static bool ToRemoveFor(DisplayAdapter adapter, string infFolder) =>
        !adapter.OnBasicDriver || (adapter.Vendor is { } vendor && HasDisplayDriver(vendor, infFolder));

    /// <summary>Whether a display driver of the vendor is installed; a file that can't be read counts as one, so DDU runs when in doubt.</summary>
    internal static bool HasDisplayDriver(DriverVendor vendor, string infFolder) =>
        Directory.EnumerateFiles(infFolder, "oem*.inf").Any(path =>
        {
            try
            {
                var inf = InfFile.Read(path);
                return inf.IsDisplay && inf.HardwareIds.Any(id => HardwareIds.VendorOf(id) == vendor);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        });
}
