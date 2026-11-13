using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace GpuBenchRunner.Core.Capture;

/// <summary>
/// Screenshots a window from the screen: restore, bring to front, read the DWM visible frame bounds,
/// then CopyFromScreen. The window must be unobscured, so 3D apps must run windowed.
/// </summary>
public static class WindowCapture
{
    public static readonly TimeSpan DefaultSettleDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Visible bounds in physical screen pixels. Uses DWMWA_EXTENDED_FRAME_BOUNDS, which excludes the invisible
    /// resize border that GetWindowRect includes on Windows 10/11; falls back to GetWindowRect.
    /// </summary>
    public static Rectangle GetVisibleBounds(IntPtr hWnd)
    {
        var hr = NativeMethods.DwmGetWindowAttribute(
            hWnd,
            NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
            out var rect,
            Marshal.SizeOf<NativeMethods.RECT>());

        if (hr != 0 && !NativeMethods.GetWindowRect(hWnd, out rect))
            throw new InvalidOperationException($"Could not read bounds of window 0x{hWnd:X}.");

        return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    /// <summary>
    /// The usable area (screen minus taskbar) of the monitor the window is mostly on, or null if unknown.
    /// </summary>
    public static Rectangle? GetWorkArea(IntPtr hWnd)
    {
        var monitor = NativeMethods.MonitorFromWindow(hWnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
            return null;
        var w = info.rcWork;
        return Rectangle.FromLTRB(w.Left, w.Top, w.Right, w.Bottom);
    }

    /// <summary>
    /// Cuts the parts of a window that hang off its monitor's usable area. A window as large as the screen (FurMark
    /// or Heaven at 1920x1080 on a 1080p monitor) would otherwise capture the taskbar over its bottom edge and a
    /// black strip where its title bar sits above the screen.
    /// </summary>
    internal static Rectangle ClipToWorkArea(Rectangle window, Rectangle? workArea) =>
        workArea is { } area ? Rectangle.Intersect(window, area) : window;

    /// <summary>The window's display scale: 1.0 at 100%, 1.5 at 150% (from the DPI Windows uses for it).</summary>
    public static double GetScale(IntPtr hWnd)
    {
        var dpi = NativeMethods.GetDpiForWindow(hWnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>
    /// Restores the window and gives it <paramref name="size"/> (screen pixels), shrunk to its monitor's usable area
    /// (screen minus taskbar) where that is smaller, centred in that area. Returns the new bounds, which can still be
    /// larger than asked when the window enforces a minimum size.
    /// </summary>
    public static Rectangle FitWithinWorkArea(IntPtr hWnd, Size size)
    {
        return GetWorkArea(hWnd) is { } area
            ? SetBounds(hWnd, FitWithin(size, area))
            : SetBounds(hWnd, new Rectangle(GetVisibleBounds(hWnd).Location, size));
    }

    /// <summary><paramref name="size"/> shrunk to <paramref name="area"/> where that is smaller, centred in it.</summary>
    internal static Rectangle FitWithin(Size size, Rectangle area)
    {
        var width = Math.Min(size.Width, area.Width);
        var height = Math.Min(size.Height, area.Height);
        return new Rectangle(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
    }

    /// <summary>Restores the window and moves it to <paramref name="bounds"/> (screen pixels). Returns the new bounds.</summary>
    public static Rectangle SetBounds(IntPtr hWnd, Rectangle bounds)
    {
        NativeMethods.ShowWindow(hWnd, SW_RESTORE);
        NativeMethods.SetWindowPos(hWnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        return GetVisibleBounds(hWnd);
    }

    private const int SW_RESTORE = 9;

    /// <summary>Screen position of the window's client area (below the title bar), in physical pixels.</summary>
    public static Point GetClientOrigin(IntPtr hWnd)
    {
        var point = new NativeMethods.POINT();
        NativeMethods.ClientToScreen(hWnd, ref point);
        return new Point(point.X, point.Y);
    }

    /// <summary>Restores a minimized window and tries hard to make it the foreground window.</summary>
    public static bool BringToFront(IntPtr hWnd)
    {
        if (NativeMethods.IsIconic(hWnd))
            NativeMethods.ShowWindow(hWnd, NativeMethods.SW_RESTORE);

        if (NativeMethods.GetForegroundWindow() == hWnd)
            return true;

        if (NativeMethods.SetForegroundWindow(hWnd))
            return true;

        // Windows blocks focus stealing; attaching to the foreground thread's input queue usually allows it.
        var foregroundThread = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out _);
        var currentThread = NativeMethods.GetCurrentThreadId();
        var attached = foregroundThread != currentThread
                       && NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            NativeMethods.BringWindowToTop(hWnd);
            return NativeMethods.SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached)
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    /// <summary>Copies the window's visible area from the screen. Caller disposes the bitmap.</summary>
    public static Bitmap CaptureBitmap(IntPtr hWnd) => CaptureBitmap(hWnd, out _);

    /// <summary>
    /// Same as <see cref="CaptureBitmap(IntPtr)"/>; <paramref name="screenBounds"/> is the screen area the bitmap
    /// shows, for turning screen positions (e.g. <see cref="GetClientOrigin"/>) into bitmap positions.
    /// </summary>
    public static Bitmap CaptureBitmap(IntPtr hWnd, out Rectangle screenBounds)
    {
        if (!NativeMethods.IsWindow(hWnd))
            throw new InvalidOperationException($"Window 0x{hWnd:X} no longer exists.");

        var bounds = ClipToWorkArea(GetVisibleBounds(hWnd), GetWorkArea(hWnd));
        screenBounds = bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            throw new InvalidOperationException($"Window 0x{hWnd:X} has no visible area on its monitor.");

        var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(bitmap);
            g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Brings the window to the front, waits <paramref name="settleDelay"/> for it to repaint, captures it and saves a PNG.
    /// Creates the target folder if needed and overwrites an existing file. Returns <paramref name="filePath"/>.
    /// </summary>
    public static async Task<string> CaptureToPngAsync(
        IntPtr hWnd,
        string filePath,
        TimeSpan? settleDelay = null,
        CancellationToken cancellationToken = default)
    {
        DpiAwareness.EnsurePerMonitorV2();

        BringToFront(hWnd);
        await Task.Delay(settleDelay ?? DefaultSettleDelay, cancellationToken).ConfigureAwait(false);

        PrepareTarget(filePath);

        using var bitmap = CaptureBitmap(hWnd);
        bitmap.Save(filePath, ImageFormat.Png);
        return filePath;
    }

    /// <summary>
    /// Creates the target folder and deletes any existing file at <paramref name="filePath"/>. Windows keeps an
    /// existing file's name case on overwrite, so without the delete an old <c>x.PNG</c> would stay uppercase.
    /// </summary>
    internal static void PrepareTarget(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var folder = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        if (File.Exists(fullPath))
            File.Delete(fullPath);
    }
}
