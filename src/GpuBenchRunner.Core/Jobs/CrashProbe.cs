using System.Diagnostics;
using System.Management;
using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.Jobs;

/// <summary>Looks for signs that a tool crashed. Swappable so the runner can be tested without real crashes.</summary>
public interface ICrashProbe
{
    /// <summary>True when <paramref name="process"/> has exited.</summary>
    bool HasExited(Process process, out int exitCode);

    /// <summary>True when the window no longer exists.</summary>
    bool IsWindowGone(IntPtr hWnd);

    /// <summary>True when Windows considers the window hung (not answering messages for ~5 s).</summary>
    bool IsHung(IntPtr hWnd);

    /// <summary>True when a Windows Error Reporting dialog ("has stopped working") is up for <paramref name="processId"/>.</summary>
    bool HasErrorReportFor(int processId);
}

public sealed class CrashProbe : ICrashProbe
{
    public static CrashProbe Instance { get; } = new();

    public bool HasExited(Process process, out int exitCode)
    {
        exitCode = 0;
        try
        {
            if (!process.HasExited)
                return false;
            exitCode = process.ExitCode;
            return true;
        }
        catch (InvalidOperationException)
        {
            // Not started or no longer associated with a process: treat as gone.
            return true;
        }
    }

    public bool IsWindowGone(IntPtr hWnd) => hWnd != IntPtr.Zero && !NativeMethods.IsWindow(hWnd);

    public bool IsHung(IntPtr hWnd) => hWnd != IntPtr.Zero && NativeMethods.IsHungAppWindow(hWnd);

    public bool HasErrorReportFor(int processId)
    {
        var werProcesses = Process.GetProcessesByName("WerFault");
        if (werProcesses.Length == 0)
            return false;

        try
        {
            // WerFault is started as "WerFault.exe -u -p <pid> -s <n>" for the crashed process.
            using var searcher = new ManagementObjectSearcher(
                "SELECT CommandLine FROM Win32_Process WHERE Name = 'WerFault.exe'");
            foreach (var item in searcher.Get())
            {
                var commandLine = item["CommandLine"] as string ?? string.Empty;
                if (commandLine.Contains($"-p {processId} ", StringComparison.Ordinal) ||
                    commandLine.EndsWith($"-p {processId}", StringComparison.Ordinal))
                    return true;
            }
        }
        catch (ManagementException)
        {
            // WMI unavailable: fall back to the exit and hung checks.
        }
        finally
        {
            foreach (var p in werProcesses)
                p.Dispose();
        }

        return false;
    }
}
