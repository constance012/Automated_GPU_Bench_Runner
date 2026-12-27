namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// Display Driver Uninstaller from the command line (option names from DDU's source, <c>AppLaunchOptions.vb</c>):
/// silent, without its Safe Mode prompt, with <c>-PreventWinUpdate</c> so Windows doesn't fetch a display driver by
/// itself (a setting that stays until DDU restores it), cleaning one vendor's drivers each. DDU only sets that after its
/// cleaning, so <see cref="WindowsDriverUpdates"/> sets it, and Windows Update's policy, before DDU starts.
/// DDU always exits with 0 and restarts nothing here; the runner restarts Windows itself. Its log is in
/// <c>DDU Logs</c> next to its exe.
/// </summary>
public static class Ddu
{
    public static IReadOnlyList<string> Arguments(IEnumerable<DriverVendor> vendors) =>
    [
        "-Silent",
        "-NoSafeModeMsg",
        "-PreventWinUpdate",
        .. vendors.Distinct().Order().Select(v => v == DriverVendor.Nvidia ? "-CleanNvidia" : "-CleanAmd"),
    ];

    /// <summary>Runs DDU and waits for it (it takes a minute or two).</summary>
    public static async Task RunAsync(string exe, IReadOnlyCollection<DriverVendor> vendors, CancellationToken cancellationToken)
    {
        if (!File.Exists(exe))
            throw new DriverPackageException($"DDU was not found at {exe}. Choose it on the Driver tab.");
        if (vendors.Count == 0)
            return;
        await SystemCommands.RunAsync(exe, Arguments(vendors), TimeSpan.FromMinutes(15), cancellationToken, captureOutput: false).ConfigureAwait(false);
    }

    public static string LogFolder(string exe) => Path.Combine(Path.GetDirectoryName(exe) ?? string.Empty, "DDU Logs");
}
