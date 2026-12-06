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

    /// <summary>
    /// Hides every dimming window until the returned pause is disposed (empty when there is none). With
    /// <paramref name="recordPath"/>, the hidden windows are noted in that file first and the file goes when they are
    /// shown again, so a runner that crashed in between can show them at its next start (<see cref="RestoreAfterCrash"/>).
    /// </summary>
    public static DimmerPause Pause(string? recordPath = null)
    {
        var windows = Find();
        if (recordPath is not null && windows.Count > 0)
            DimmerRecord.Write(recordPath, windows);
        foreach (var window in windows)
            NativeMethods.ShowWindow(window.Handle, NativeMethods.SW_HIDE);
        return new DimmerPause(windows, recordPath);
    }

    /// <summary>
    /// Shows the dimming windows a crashed runner left hidden (noted in <paramref name="recordPath"/>), when they still
    /// belong to the same, still running program; then deletes the note. Returns the programs whose dimming came back.
    /// </summary>
    public static IReadOnlyList<string> RestoreAfterCrash(string recordPath)
    {
        var windows = DimmerRecord.Read(recordPath);
        var restored = new List<string>();
        foreach (var window in windows)
        {
            if (!NativeMethods.IsWindow(window.Handle) || NativeMethods.IsWindowVisible(window.Handle))
                continue;
            NativeMethods.GetWindowThreadProcessId(window.Handle, out var pid);
            if (pid != window.ProcessId)
                continue; // the handle was reused by another program
            NativeMethods.ShowWindow(window.Handle, NativeMethods.SW_SHOWNA);
            restored.Add(window.ProcessName);
        }

        DimmerRecord.Delete(recordPath);
        return restored.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
public sealed class DimmerPause(IReadOnlyList<DimmerWindow> windows, string? recordPath = null) : IDisposable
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

        if (recordPath is not null)
            DimmerRecord.Delete(recordPath);
    }
}

/// <summary>The note of hidden dimming windows, kept while they are hidden (JSON in the runner's data folder).</summary>
internal static class DimmerRecord
{
    private sealed record Entry(long Handle, int ProcessId, string ProcessName);

    public static void Write(string path, IReadOnlyList<DimmerWindow> windows)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
            var entries = windows.Select(w => new Entry(w.Handle.ToInt64(), w.ProcessId, w.ProcessName)).ToList();
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(entries));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the note the windows are still shown again after the job; only a crash would leave them hidden.
        }
    }

    public static IReadOnlyList<DimmerWindow> Read(string path)
    {
        try
        {
            if (!File.Exists(path))
                return [];
            var entries = System.Text.Json.JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? [];
            return entries.Select(e => new DimmerWindow(new IntPtr(e.Handle), e.ProcessId, e.ProcessName)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return [];
        }
    }

    public static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Read again (and found shown already) at the next start.
        }
    }
}
