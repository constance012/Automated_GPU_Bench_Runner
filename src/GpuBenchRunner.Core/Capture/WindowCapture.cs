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
    public static Bitmap CaptureBitmap(IntPtr hWnd)
    {
        if (!NativeMethods.IsWindow(hWnd))
            throw new InvalidOperationException($"Window 0x{hWnd:X} no longer exists.");

        var bounds = GetVisibleBounds(hWnd);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            throw new InvalidOperationException($"Window 0x{hWnd:X} has empty bounds {bounds}.");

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
