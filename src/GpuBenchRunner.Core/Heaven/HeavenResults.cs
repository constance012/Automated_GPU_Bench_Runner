using System.Drawing;

namespace GpuBenchRunner.Core.Heaven;

/// <summary>
/// Finds Heaven 4.0's results dialog in a screenshot and works out the crop. The dialog sits in the middle of the
/// window and has a distinctive frame: a light outer edge, about 8 px of dark navy (22,37,48), then the slate panel
/// (48,75,92). Scanning outward from the centre for that dark band on all four sides finds it whatever its width
/// (which grows with the GPU name).
/// </summary>
public static class HeavenResults
{
    public const int Margin = 15;

    private static readonly Color Frame = Color.FromArgb(22, 37, 48);
    private static readonly Color Panel = Color.FromArgb(48, 75, 92);
    private const int FrameTolerance = 10;
    private const int PanelTolerance = 10;
    private const int MinFrameRun = 5;
    private const int OuterEdge = 3;
    private const int MinDialogSize = 200;

    /// <summary>The dialog's outer bounds in <paramref name="frame"/>, or null when it is not on screen.</summary>
    public static Rectangle? FindDialog(Bitmap frame)
    {
        var cx = frame.Width / 2;
        var cy = frame.Height / 2;

        var left = FindFrame(frame, cx, cy, -1, 0);
        var right = FindFrame(frame, cx, cy, 1, 0);
        var top = FindFrame(frame, cx, cy, 0, -1);
        var bottom = FindFrame(frame, cx, cy, 0, 1);
        if (left is null || right is null || top is null || bottom is null)
            return null;

        var bounds = Rectangle.FromLTRB(
            Math.Max(0, left.Value.Outer - OuterEdge),
            Math.Max(0, top.Value.Outer - OuterEdge),
            Math.Min(frame.Width, right.Value.Outer + OuterEdge + 1),
            Math.Min(frame.Height, bottom.Value.Outer + OuterEdge + 1));
        if (bounds.Width < MinDialogSize || bounds.Height < MinDialogSize)
            return null;

        // The slate panel must be just inside the frame on the left and right.
        return IsPanel(frame.GetPixel(left.Value.Inner + 6, cy)) && IsPanel(frame.GetPixel(right.Value.Inner - 6, cy))
            ? bounds
            : null;
    }

    /// <summary>
    /// The saved area: the dialog plus <see cref="Margin"/> px left, right and below, extended up to
    /// <paramref name="top"/> (the top of the 3D view, where the Afterburner overlay sits), clamped to the frame.
    /// </summary>
    public static Rectangle CropArea(Rectangle dialog, Size frame, int top)
    {
        var left = Math.Max(0, dialog.Left - Margin);
        var right = Math.Min(frame.Width, dialog.Right + Margin);
        var bottom = Math.Min(frame.Height, dialog.Bottom + Margin);
        var cropTop = Math.Clamp(top, 0, Math.Max(0, dialog.Top));
        return Rectangle.FromLTRB(left, cropTop, right, bottom);
    }

    /// <summary>Walks from the centre in one direction to the dark frame band; returns its inner and outer edge.</summary>
    private static (int Inner, int Outer)? FindFrame(Bitmap frame, int x, int y, int dx, int dy)
    {
        var limit = dx != 0 ? frame.Width : frame.Height;
        var run = 0;
        var inner = -1;

        for (var step = 0; ; step++)
        {
            var px = x + dx * step;
            var py = y + dy * step;
            if (px < 0 || py < 0 || px >= frame.Width || py >= frame.Height)
                return null;

            if (IsFrame(frame.GetPixel(px, py)))
            {
                if (run == 0)
                    inner = dx != 0 ? px : py;
                run++;
                continue;
            }

            if (run >= MinFrameRun)
                return (inner, dx != 0 ? px - dx : py - dy);
            run = 0;

            if (step > limit)
                return null;
        }
    }

    private static bool IsFrame(Color c) => Near(c, Frame, FrameTolerance);

    private static bool IsPanel(Color c) => Near(c, Panel, PanelTolerance);

    private static bool Near(Color c, Color target, int tolerance) =>
        Math.Abs(c.R - target.R) <= tolerance && Math.Abs(c.G - target.G) <= tolerance && Math.Abs(c.B - target.B) <= tolerance;
}
