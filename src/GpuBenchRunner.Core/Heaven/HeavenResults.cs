using System.Drawing;
using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.Heaven;

/// <summary>
/// Finds Heaven 4.0's results dialog in a screenshot and works out the crop. The dialog sits in the middle of the
/// window and has a distinctive frame: a light outer edge, about 8 px of dark navy (22,37,48), then the slate panel
/// (48,75,92). Scanning outward from the centre for that dark band on all four sides finds it whatever its width
/// (which grows with the GPU name). Its brightness varies between PCs while its hue stays (on a 1440p PC behind a
/// Parsec virtual display it was drawn at about 45 %: band (10,16,21), panel (21,33,40)), so the colours are tried
/// at full brightness, a little brighter, and darker down to <see cref="MinBrightness"/>.
/// </summary>
public static class HeavenResults
{
    public const int Margin = 15;

    private static readonly Color Frame = Color.FromArgb(22, 37, 48);
    private static readonly Color Panel = Color.FromArgb(48, 75, 92);
    private const int Tolerance = 10;
    private const int MinTolerance = 4;

    /// <summary>The darkest the dialog is looked for at, as a share of its colours on the bench.</summary>
    public const double MinBrightness = 0.3;

    private const double MaxBrightness = 1.2;
    private const double BrightnessStep = 0.05;
    private const int MinFrameRun = 5;
    private const int OuterEdge = 3;
    private const int MinDialogSize = 200;

    /// <summary>The dialog's outer bounds in <paramref name="frame"/>, or null when it is not on screen.</summary>
    public static Rectangle? FindDialog(Bitmap frame)
    {
        // Full brightness first (the bench), then brighter, then darker, in small steps.
        var levels = new List<double> { 1.0 };
        for (var k = 1.0 + BrightnessStep; k <= MaxBrightness + 1e-9; k += BrightnessStep)
            levels.Add(k);
        for (var k = 1.0 - BrightnessStep; k >= MinBrightness - 1e-9; k -= BrightnessStep)
            levels.Add(k);

        foreach (var brightness in levels)
        {
            if (FindDialog(frame, brightness) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>The dialog drawn at <paramref name="brightness"/> times its bench colours, or null.</summary>
    internal static Rectangle? FindDialog(Bitmap frame, double brightness)
    {
        var colors = new DialogColors(Scale(Frame, brightness), Scale(Panel, brightness),
            Math.Max(MinTolerance, (int)Math.Round(Tolerance * Math.Min(1.0, brightness))));
        var cx = frame.Width / 2;
        var cy = frame.Height / 2;

        var left = FindFrame(frame, colors, cx, cy, -1, 0);
        if (left is null)
            return null;
        var right = FindFrame(frame, colors, cx, cy, 1, 0);
        var top = FindFrame(frame, colors, cx, cy, 0, -1);
        var bottom = FindFrame(frame, colors, cx, cy, 0, 1);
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
        return colors.IsPanel(PixelReader.Of(frame).GetPixel(left.Value.Inner + 6, cy)) && colors.IsPanel(PixelReader.Of(frame).GetPixel(right.Value.Inner - 6, cy))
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
    private static (int Inner, int Outer)? FindFrame(Bitmap frame, DialogColors colors, int x, int y, int dx, int dy)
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

            if (colors.IsFrame(PixelReader.Of(frame).GetPixel(px, py)))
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

    private static Color Scale(Color c, double k) =>
        Color.FromArgb(Math.Min(255, (int)Math.Round(c.R * k)), Math.Min(255, (int)Math.Round(c.G * k)), Math.Min(255, (int)Math.Round(c.B * k)));

    private sealed record DialogColors(Color Frame, Color Panel, int Tolerance)
    {
        public bool IsFrame(Color c) => Near(c, Frame, Tolerance);

        public bool IsPanel(Color c) => Near(c, Panel, Tolerance);
    }

    private static bool Near(Color c, Color target, int tolerance) =>
        Math.Abs(c.R - target.R) <= tolerance && Math.Abs(c.G - target.G) <= tolerance && Math.Abs(c.B - target.B) <= tolerance;
}
