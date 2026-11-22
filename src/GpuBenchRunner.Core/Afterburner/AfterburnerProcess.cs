using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.Afterburner;

/// <summary>The running MSI Afterburner, as far as relabelling its graphs needs it.</summary>
public interface IAfterburnerProcess
{
    bool IsRunning { get; }

    /// <summary>The running Afterburner's exe, or null when it isn't running (or its path can't be read).</summary>
    string? RunningExePath();

    /// <summary>Asks Afterburner to exit and waits for it; false when it has no window to ask or is still running.</summary>
    Task<bool> CloseAsync(TimeSpan timeout, CancellationToken cancellationToken = default);

    void Start(string exePath);
}

/// <summary>
/// MSI Afterburner's process. It is closed the way its own close button would: WM_CLOSE to its main window (hidden in
/// the tray, an MFC window titled "MSI Afterburner"), so it shuts down through its own code and hands fan control
/// back. It is never killed: a killed Afterburner could leave a software fan curve's last speed in place. The
/// runner is elevated and Afterburner needs admin, so it is started directly.
/// </summary>
public sealed class AfterburnerProcess : IAfterburnerProcess
{
    public const string ProcessName = "MSIAfterburner";
    private const string MainWindowTitle = "MSI Afterburner";
    private const string MfcClassPrefix = "Afx:";

    public static string DefaultExePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner", "MSIAfterburner.exe");

    public bool IsRunning
    {
        get
        {
            var processes = Process.GetProcessesByName(ProcessName);
            foreach (var process in processes)
                process.Dispose();
            return processes.Length > 0;
        }
    }

    public string? RunningExePath()
    {
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { Length: > 0 } path)
                        return path;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // Not elevated, or it just exited.
                }
            }
        }

        return null;
    }

    public async Task<bool> CloseAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            if (processes.Length == 0)
                return true;

            var asked = false;
            foreach (var process in processes)
            {
                foreach (var window in MainWindows(process.Id))
                    asked |= NativeMethods.PostMessage(window, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }

            if (!asked)
                return false;

            using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timer.CancelAfter(timeout);
            try
            {
                foreach (var process in processes)
                    await process.WaitForExitAsync(timer.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            return true;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    public void Start(string exePath) =>
        Process.Start(new ProcessStartInfo(exePath)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
        })?.Dispose();

    /// <summary>
    /// Brings up Afterburner's window. A running Afterburner is launched again, which makes it show its existing
    /// window (it stays a single instance, even from the tray). One that isn't running is started; when it then
    /// stays hidden in the tray ("Start minimized" in its settings), it is launched once more the same way.
    /// </summary>
    public async Task OpenAsync(string exePath, CancellationToken cancellationToken = default)
    {
        if (IsRunning)
        {
            Start(exePath);
            return;
        }

        Start(exePath);
        for (var i = 0; i < 30 && !HasMainWindow(); i++)
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        await Task.Delay(1500, cancellationToken).ConfigureAwait(false); // its skin window shows a moment after
        if (HasMainWindow() && !HasVisibleWindow())
            Start(exePath);
    }

    private static bool HasMainWindow() => ForEachProcess(id => MainWindows(id).Count > 0);

    private static bool HasVisibleWindow() => ForEachProcess(id =>
    {
        var visible = false;
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == (uint)id && NativeMethods.IsWindowVisible(hWnd))
                visible = true;
            return !visible;
        }, IntPtr.Zero);
        return visible;
    });

    private static bool ForEachProcess(Func<int, bool> test)
    {
        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            return processes.Any(p => test(p.Id));
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    /// <summary>The process's own top-level MFC window titled "MSI Afterburner", visible or not.</summary>
    private static List<IntPtr> MainWindows(int processId)
    {
        var windows = new List<IntPtr>();
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid != (uint)processId || NativeMethods.GetWindow(hWnd, NativeMethods.GW_OWNER) != IntPtr.Zero)
                return true;

            var className = new StringBuilder(256);
            NativeMethods.GetClassName(hWnd, className, className.Capacity);
            if (className.ToString().StartsWith(MfcClassPrefix, StringComparison.Ordinal) &&
                WindowFinder.GetTitle(hWnd).Trim().Equals(MainWindowTitle, StringComparison.OrdinalIgnoreCase))
                windows.Add(hWnd);
            return true;
        }, IntPtr.Zero);
        return windows;
    }
}
