using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace GpuBenchRunner.Core.Capture;

/// <summary>A window that darkens a whole monitor, and the program that owns it.</summary>
public sealed record DimmerWindow(IntPtr Handle, int ProcessId, string ProcessName);

/// <summary>
/// Screen dimmers such as Dimmer (nelsonpires.com) darken a monitor with a see-through black window kept above every
/// other one (extended styles layered + transparent + topmost, the size of the monitor; Dimmer 2.0.1 at 56 % left the
/// screen at 44 %). The runner copies windows from the screen, so it copies that darkening too: every screenshot comes
/// out dark and FurMark's and OCCT's colour checks fail. <see cref="Pause"/> hides those windows for a job and
/// <see cref="DimmerPause.Dispose"/> shows them again, so the dimmer itself keeps running with its settings.
/// </summary>
public static class ScreenDimmers
{
    /// <summary>The share of a monitor a window must cover to count as a dimmer.</summary>
    public const double MinCover = 0.9;

    private const int OverlayStyles = NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOPMOST;

    /// <summary>True for a click-through window above all others (layered, transparent, topmost) that covers its monitor.</summary>
    public static bool IsDimmingOverlay(int extendedStyle, Rectangle window, Rectangle monitor)
    {
        if ((extendedStyle & OverlayStyles) != OverlayStyles || monitor.Width <= 0 || monitor.Height <= 0)
            return false;
        var covered = Rectangle.Intersect(window, monitor);
        return (double)covered.Width * covered.Height >= MinCover * monitor.Width * monitor.Height;
    }

    /// <summary>Every visible dimming window of another program.</summary>
    public static IReadOnlyList<DimmerWindow> Find()
    {
        var own = Environment.ProcessId;
        var found = new List<DimmerWindow>();
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
                return true;
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == own || !NativeMethods.GetWindowRect(hWnd, out var rect))
                return true;

            var monitor = MonitorOf(hWnd);
            var window = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (monitor is { } area && IsDimmingOverlay(NativeMethods.GetWindowLong(hWnd, NativeMethods.GWL_EXSTYLE), window, area))
                found.Add(new DimmerWindow(hWnd, (int)pid, ProcessName((int)pid)));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Hides every dimming window until the returned pause is disposed (empty when there is none).</summary>
    public static DimmerPause Pause()
    {
        var windows = Find();
        foreach (var window in windows)
            NativeMethods.ShowWindow(window.Handle, NativeMethods.SW_HIDE);
        return new DimmerPause(windows);
    }

    private static Rectangle? MonitorOf(IntPtr hWnd)
    {
        var monitor = NativeMethods.MonitorFromWindow(hWnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
            return null;
        var m = info.rcMonitor;
        return Rectangle.FromLTRB(m.Left, m.Top, m.Right, m.Bottom);
    }

    private static string ProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return $"PID {pid}";
        }
    }
}

/// <summary>Dimming windows hidden for a job; disposing shows them again (those that still exist). Safe to dispose twice.</summary>
public sealed class DimmerPause(IReadOnlyList<DimmerWindow> windows) : IDisposable
{
    private bool _restored;

    public IReadOnlyList<DimmerWindow> Windows { get; } = windows;

    /// <summary>The programs whose dimming was paused, e.g. "Dimmer".</summary>
    public IReadOnlyList<string> Programs => Windows.Select(w => w.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public void Dispose()
    {
        if (_restored)
            return;
        _restored = true;
        foreach (var window in Windows)
        {
            if (NativeMethods.IsWindow(window.Handle))
                NativeMethods.ShowWindow(window.Handle, NativeMethods.SW_SHOWNA);
        }
    }
}
