using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// Restarts and Safe Mode for the Driver tab. The next boot is marked as Safe Mode with
/// <c>bcdedit /set {current} safeboot minimal</c>; the runner clears that mark as soon as it starts in Safe Mode, so the
/// restart after is a normal one. Scheduled tasks don't run in Safe Mode, so the runner gets there through a RunOnce
/// entry whose name starts with <c>*</c> (Windows runs those in Safe Mode too).
/// </summary>
public static class WindowsBoot
{
    private const string RunOnceKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string RunOnceName = "*GpuBenchRunner";
    private const int SM_CLEANBOOT = 67;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    /// <summary>True when Windows started in Safe Mode (with or without networking).</summary>
    public static bool InSafeMode => GetSystemMetrics(SM_CLEANBOOT) != 0;

    internal static IReadOnlyList<string> SafeBootArguments(bool on) =>
        on ? ["/set", "{current}", "safeboot", "minimal"] : ["/deletevalue", "{current}", "safeboot"];

    /// <summary>Marks the next boot as Safe Mode, or clears the mark (clearing when none is set is fine).</summary>
    public static async Task SetSafeModeNextBootAsync(bool on, CancellationToken cancellationToken)
    {
        var result = await SystemCommands.RunAsync(SystemCommands.System32("bcdedit.exe"), SafeBootArguments(on), TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        if (on && !result.Succeeded)
            throw new DriverPackageException($"bcdedit could not mark the next boot as Safe Mode: {result.Output}");
    }

    /// <summary>Starts <paramref name="exe"/> at the next sign-in, Safe Mode included, once.</summary>
    public static void RunOnceAtNextSignIn(string exe, string arguments)
    {
        using var key = Registry.LocalMachine.CreateSubKey(RunOnceKey, writable: true);
        key.SetValue(RunOnceName, $"\"{exe}\" {arguments}".Trim(), RegistryValueKind.String);
    }

    public static void RemoveRunOnce()
    {
        using var key = Registry.LocalMachine.OpenSubKey(RunOnceKey, writable: true);
        key?.DeleteValue(RunOnceName, throwOnMissingValue: false);
    }

    internal static IReadOnlyList<string> RestartArguments(string reason) => ["/r", "/t", "10", "/c", reason];

    /// <summary>Restarts Windows in 10 seconds.</summary>
    public static async Task RestartAsync(string reason, CancellationToken cancellationToken)
    {
        var result = await SystemCommands.RunAsync(SystemCommands.System32("shutdown.exe"), RestartArguments(reason), TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            throw new DriverPackageException($"Windows could not be restarted: {result.Output}");
    }
}
