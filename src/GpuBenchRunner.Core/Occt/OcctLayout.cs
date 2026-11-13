using System.Drawing;

namespace GpuBenchRunner.Core.Occt;

public enum OcctPopup
{
    None,
    Countdown,
    StartEnabled,
}

/// <summary>
/// Where things are in OCCT 17.1.10's window and how to read its state from pixels. OCCT (Avalonia) exposes nothing to
/// UI Automation, so the runner clicks positions and samples colours. Everything is measured on the 1525x900 window
/// the runner sets through OCCT.config.json and scaled to the real size.
/// </summary>
public static class OcctLayout
{
    public static readonly Size Reference = new(1525, 900);

    // Clicks.
    public static readonly Point StabilityTest = new(85, 195);
    public static readonly Point VramTest = new(254, 446);
    public static readonly Point Start = new(253, 869);
    public static readonly Point Monitoring = new(85, 470);
    public static readonly Point PopupStart = new(762, 762);
    public static readonly Point ExpandPanel = new(1311, 522);
    public static readonly Point HardwareBar = new(1200, 90);

    /// <summary>A spot on the title bar with no tooltip, to park the mouse before capturing.</summary>
    public static readonly Point ParkMouse = new(760, 17);

    /// <summary>Height of OCCT's red title bar; the saved crop starts below it.</summary>
    public const int TitleBarHeight = 35;

    // Samples.
    private static readonly Point PopupButtonSample = new(700, 762);
    private static readonly Point CollapsedPanelSample = new(1150, 300);
    private static readonly Rectangle FinishedIcon = Rectangle.FromLTRB(1008, 482, 1034, 506);
    private static readonly Rectangle StatusDots = Rectangle.FromLTRB(1025, 175, 1088, 238);
    private const int BarTop = 40;
    private const int BarBottom = 135;
    private const int ScrollBarRow = 140;
    private const int ScrollTrackMargin = 16;
    private const int MinThumbRun = 8;

    private static readonly Color Green = Color.FromArgb(79, 182, 58);
    private static readonly Color DimGreen = Color.FromArgb(44, 83, 38);
    private static readonly Color ChartTeal = Color.FromArgb(18, 77, 99);
    private static readonly Color Bar = Color.FromArgb(48, 48, 53);
    private static readonly Color Separator = Color.FromArgb(25, 26, 32);
    private static readonly Color Thumb = Color.FromArgb(105, 105, 108);

    public static Point Scale(Point reference, Size actual) =>
        new(reference.X * actual.Width / Reference.Width, reference.Y * actual.Height / Reference.Height);

    private static Rectangle Scale(Rectangle reference, Size actual) =>
        Rectangle.FromLTRB(
            reference.Left * actual.Width / Reference.Width,
            reference.Top * actual.Height / Reference.Height,
            reference.Right * actual.Width / Reference.Width,
            reference.Bottom * actual.Height / Reference.Height);

    /// <summary>The free version's "Enjoying OCCT?" pop-up: absent, counting down, or its START unlocked.</summary>
    public static OcctPopup ReadPopup(Bitmap frame)
    {
        var c = Sample(frame, PopupButtonSample);
        if (Near(c, Green, 20))
            return OcctPopup.StartEnabled;
        return Near(c, DimGreen, 15) ? OcctPopup.Countdown : OcctPopup.None;
    }

    /// <summary>True when the Monitoring page's status panel is collapsed (charts show where the panel would be).</summary>
    public static bool IsPanelCollapsed(Bitmap frame) => Near(Sample(frame, CollapsedPanelSample), ChartTeal, 20);

    /// <summary>
    /// True when the expanded status panel's 5th log line has its status icon ("Schedule Completed" after a clean
    /// run), i.e. the test ran to the end. Red counts too: a run with errors logs red entries. Only meaningful on
    /// the Monitoring page with the panel expanded.
    /// </summary>
    public static bool IsFinished(Bitmap frame) =>
        Count(frame, Scale(FinishedIcon, frame.Size), c => Near(c, Green, 35) || IsRed(c)) >= 20;

    /// <summary>
    /// True when the status dots are mostly red instead of green (OCCT found VRAM errors). Only meaningful on the
    /// Monitoring page with the panel expanded (elsewhere the area holds other red elements).
    /// </summary>
    public static bool HasErrors(Bitmap frame)
    {
        var area = Scale(StatusDots, frame.Size);
        var green = Count(frame, area, c => Near(c, Green, 35));
        var red = Count(frame, area, IsRed);
        return red > green;
    }

    private static bool IsRed(Color c) => c.R > 150 && c.G < 90 && c.B < 90;

    /// <summary>
    /// The saved area: from the hardware bar's last separator (the one before the GPU section) to the right edge,
    /// below the title bar. The separator is found by its colour because its position depends on the CPU and memory
    /// text; when it cannot be found, the left 56% of the window (where it sits at 1525 px) is cut.
    /// </summary>
    public static Rectangle CropArea(Bitmap frame)
    {
        var left = FindGpuSeparator(frame) ?? frame.Width * 850 / Reference.Width;
        var top = TitleBarHeight * frame.Height / Reference.Height;
        return Rectangle.FromLTRB(left, top, frame.Width, frame.Height);
    }

    /// <summary>
    /// The hardware bar's scroll thumb (left and right x), or null when the bar fits and shows no scroll bar. The thumb
    /// is a grey (105,105,108) strip on the bar's bottom row; the track has the bar's own colour.
    /// </summary>
    public static (int Left, int Right)? FindScrollThumb(Bitmap frame)
    {
        var y = ScrollBarRow * frame.Height / Reference.Height;
        int? left = null;
        int? right = null;
        var run = 0;

        for (var x = 0; x < frame.Width; x++)
        {
            if (Near(frame.GetPixel(x, y), Thumb, 10))
            {
                run++;
                if (run == MinThumbRun)
                {
                    left ??= x - MinThumbRun + 1;
                    right = x;
                }
                else if (run > MinThumbRun)
                {
                    right = x;
                }
            }
            else
            {
                run = 0;
            }
        }

        return left is null || right is null ? null : (left.Value, right.Value);
    }

    /// <summary>
    /// True when the hardware bar shows its right end: no scroll bar at all, or the thumb touches the track's right
    /// end (16 px from the window edge, like its left end).
    /// </summary>
    public static bool IsBarScrolledRight(Bitmap frame) =>
        FindScrollThumb(frame) is not { } thumb || thumb.Right >= frame.Width - ScrollTrackMargin - 4;

    /// <summary>x of the rightmost 2 px dark separator line in the hardware bar, or null.</summary>
    public static int? FindGpuSeparator(Bitmap frame)
    {
        var top = BarTop * frame.Height / Reference.Height;
        var bottom = BarBottom * frame.Height / Reference.Height;
        var rows = Enumerable.Range(0, 11).Select(i => top + (bottom - top) * i / 10).ToList();
        int? best = null;

        // Whole width: once the bar is scrolled right, the GPU section's separator can sit far to the left.
        for (var x = 2; x < frame.Width - 3; x++)
        {
            // A separator column is dark with bar colour on both sides, in most sampled rows (the overlay of other
            // tools may cover a few).
            var hits = rows.Count(y =>
                Near(frame.GetPixel(x, y), Separator, 8) && Near(frame.GetPixel(x + 1, y), Separator, 8) &&
                Near(frame.GetPixel(x - 1, y), Bar, 6) && Near(frame.GetPixel(x + 2, y), Bar, 6));
            if (hits >= rows.Count / 2)
                best = x;
        }

        return best;
    }

    private static Color Sample(Bitmap frame, Point reference)
    {
        var p = Scale(reference, frame.Size);
        return frame.GetPixel(Math.Clamp(p.X, 0, frame.Width - 1), Math.Clamp(p.Y, 0, frame.Height - 1));
    }

    private static int Count(Bitmap frame, Rectangle area, Func<Color, bool> match)
    {
        var count = 0;
        for (var y = Math.Max(0, area.Top); y < Math.Min(frame.Height, area.Bottom); y++)
        for (var x = Math.Max(0, area.Left); x < Math.Min(frame.Width, area.Right); x++)
        {
            if (match(frame.GetPixel(x, y)))
                count++;
        }

        return count;
    }

    private static bool Near(Color c, Color target, int tolerance) =>
        Math.Abs(c.R - target.R) <= tolerance && Math.Abs(c.G - target.G) <= tolerance && Math.Abs(c.B - target.B) <= tolerance;
}
