using System.Drawing;
using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.Occt;

public enum OcctPopup
{
    None,
    Countdown,
    StartEnabled,
}

/// <summary>Which window edge (or centre) a position in OCCT's layout follows when the window changes size.</summary>
public enum Anchor
{
    /// <summary>Sidebar, test list, title bar, hardware bar rows.</summary>
    TopLeft,

    /// <summary>The START button at the bottom of the sidebar.</summary>
    BottomLeft,

    /// <summary>The status panel's Go Back button at the bottom right.</summary>
    BottomRight,

    /// <summary>The status panel and the right end of the hardware bar.</summary>
    TopRight,

    /// <summary>The "Enjoying OCCT?" pop-up and the update dialog.</summary>
    Center,

    /// <summary>Horizontally centred, measured from the top (the title bar).</summary>
    TopCenter,

    /// <summary>The status panel's expand tab: right side, halfway down the content below the hardware bar.</summary>
    RightContentMiddle,
}

/// <summary>
/// A position in OCCT's layout, in OCCT's own units (pixels at 100% display scaling): X and Y are distances from the
/// anchor (from the right for right anchors, from the bottom for bottom anchors, from the centre for centre anchors).
/// </summary>
public readonly record struct Spot(Anchor Anchor, int X, int Y);

/// <summary>
/// Where things are in OCCT 17.1.10's window and how to read its state from pixels. OCCT (Avalonia) exposes nothing
/// to UI Automation, so the runner clicks positions and samples colours.
/// </summary>
/// <remarks>
/// OCCT does not stretch its layout with the window: the sidebar keeps its width on the left, the status panel keeps
/// its width on the right, the pop-up stays centred, and on a scaled display (e.g. a TV at 150%) everything is drawn
/// that much larger. So every position is a <see cref="Spot"/> anchored to the edge it follows, in units measured at
/// 100% (on a 1525x900 window), multiplied by the window's display scale. The step sizes OCCT to the usable screen
/// so the window always fits.
/// </remarks>
public static class OcctLayout
{
    // Clicks.
    public static readonly Spot StabilityTest = new(Anchor.TopLeft, 85, 195);
    public static readonly Spot VramTest = new(Anchor.TopLeft, 254, 446);
    public static readonly Spot Monitoring = new(Anchor.TopLeft, 85, 470);
    public static readonly Spot Start = new(Anchor.BottomLeft, 253, 31);
    public static readonly Spot PopupStart = new(Anchor.Center, 0, 312);
    public static readonly Spot ExpandPanel = new(Anchor.RightContentMiddle, 214, 0);
    public static readonly Spot HardwareBar = new(Anchor.TopRight, 325, 90);

    /// <summary>The update dialog's Cancel button (never its Update button, 100 units to the right).</summary>
    public static readonly Spot UpdateCancel = new(Anchor.Center, -55, 55);

    /// <summary>A spot on the title bar with no tooltip, to park the mouse before capturing.</summary>
    public static readonly Spot ParkMouse = new(Anchor.TopCenter, 0, 17);

    /// <summary>Height of OCCT's red title bar; the saved crop starts below it.</summary>
    public const int TitleBarHeight = 35;

    // Samples.
    private static readonly Spot PopupButtonSample = new(Anchor.Center, -62, 312);

    /// <summary>
    /// Points on the expanded status panel's wide red Go Back button, clear of its icon and text. Collapsed, the panel
    /// is a slim column whose only red is a small close button nearer the edge, so these show charts or background.
    /// </summary>
    private static readonly Spot[] GoBackSamples =
    [
        new(Anchor.BottomRight, 480, 45), new(Anchor.BottomRight, 400, 45),
        new(Anchor.BottomRight, 480, 35), new(Anchor.BottomRight, 400, 35),
    ];

    /// <summary>
    /// The "Update available !" dialog OCCT shows at launch when a newer version is out, centred in the window: 501x186
    /// units, a red header (centre -93..-43), a grey body, and red Cancel (-95..-15) and Update buttons (centre +39..+72).
    /// Header points clear of its icon, title and close cross; body points clear of its text and buttons.
    /// </summary>
    private static readonly Spot[] UpdateHeaderSamples =
    [
        new(Anchor.Center, -200, -88), new(Anchor.Center, 0, -88), new(Anchor.Center, 150, -88), new(Anchor.Center, 150, -55),
    ];

    private static readonly Spot[] UpdateBodySamples =
    [
        new(Anchor.Center, -220, -30), new(Anchor.Center, 220, -30), new(Anchor.Center, -220, 60), new(Anchor.Center, 220, 60),
    ];

    private static readonly Spot[] UpdateCancelSamples = [new(Anchor.Center, -90, 54), new(Anchor.Center, -20, 54)];

    /// <summary>The 5th log line's icon: 517..491 from the right edge, 482..506 from the top.</summary>
    private static readonly (int FromRightLeft, int Top, int FromRightRight, int Bottom) FinishedIcon = (517, 482, 491, 506);

    /// <summary>The ring of status dots: 500..437 from the right edge, 175..238 from the top.</summary>
    private static readonly (int FromRightLeft, int Top, int FromRightRight, int Bottom) StatusDots = (500, 175, 437, 238);

    /// <summary>The hardware bar's top edge (below the title bar) where the expand tab's vertical span starts.</summary>
    private const int ContentTop = 145;
    private const int BarTop = 40;
    private const int BarBottom = 135;
    private const int ScrollBarRow = 140;
    private const int ScrollTrackMargin = 16;
    private const int MinThumbRun = 8;

    /// <summary>Where the GPU separator sits from the right edge on a 1525-wide window, when it cannot be found.</summary>
    private const int FallbackSeparatorFromRight = 675;

    private static readonly Color Green = Color.FromArgb(79, 182, 58);
    private static readonly Color DimGreen = Color.FromArgb(44, 83, 38);
    private static readonly Color ButtonRed = Color.FromArgb(206, 37, 46);
    private static readonly Color Bar = Color.FromArgb(48, 48, 53);
    private static readonly Color Separator = Color.FromArgb(25, 26, 32);
    private static readonly Color Thumb = Color.FromArgb(105, 105, 108);

    /// <summary>
    /// The pixel position of <paramref name="spot"/> inside a window of <paramref name="window"/> pixels drawn at
    /// <paramref name="scale"/> (1.0 at 100%, 1.5 at 150%).
    /// </summary>
    public static Point Resolve(Spot spot, Size window, double scale)
    {
        int S(int v) => (int)Math.Round(v * scale);
        return spot.Anchor switch
        {
            Anchor.TopLeft => new Point(S(spot.X), S(spot.Y)),
            Anchor.BottomLeft => new Point(S(spot.X), window.Height - S(spot.Y)),
            Anchor.BottomRight => new Point(window.Width - S(spot.X), window.Height - S(spot.Y)),
            Anchor.TopRight => new Point(window.Width - S(spot.X), S(spot.Y)),
            Anchor.Center => new Point(window.Width / 2 + S(spot.X), window.Height / 2 + S(spot.Y)),
            Anchor.TopCenter => new Point(window.Width / 2 + S(spot.X), S(spot.Y)),
            Anchor.RightContentMiddle => new Point(window.Width - S(spot.X), (S(ContentTop) + window.Height) / 2 + S(spot.Y)),
            _ => throw new ArgumentOutOfRangeException(nameof(spot)),
        };
    }

    private static Rectangle FromRight((int FromRightLeft, int Top, int FromRightRight, int Bottom) r, Size window, double scale) =>
        Rectangle.FromLTRB(
            window.Width - (int)Math.Round(r.FromRightLeft * scale),
            (int)Math.Round(r.Top * scale),
            window.Width - (int)Math.Round(r.FromRightRight * scale),
            (int)Math.Round(r.Bottom * scale));

    /// <summary>
    /// The free version's "Enjoying OCCT?" pop-up: absent, counting down, or its START unlocked. The pop-up is centred
    /// in the window, so pass the window's size when it is taller than the capture (OCCT's minimum height can push its
    /// bottom under the taskbar, where captures are cut off).
    /// </summary>
    public static OcctPopup ReadPopup(Bitmap frame, double scale, Size? window = null)
    {
        var c = Sample(frame, PopupButtonSample, scale, window);
        if (Near(c, Green, 20))
            return OcctPopup.StartEnabled;
        return Near(c, DimGreen, 15) ? OcctPopup.Countdown : OcctPopup.None;
    }

    /// <summary>
    /// True when OCCT's "Update available !" dialog is open: its red header, grey body and red Cancel button, centred
    /// in the window. Pass the window's size when it is taller than the capture.
    /// </summary>
    public static bool IsUpdateDialogShown(Bitmap frame, double scale, Size? window = null) =>
        UpdateHeaderSamples.All(spot => Near(Sample(frame, spot, scale, window), ButtonRed, 25)) &&
        UpdateBodySamples.All(spot => Near(Sample(frame, spot, scale, window), Bar, 10)) &&
        UpdateCancelSamples.All(spot => Near(Sample(frame, spot, scale, window), ButtonRed, 25));

    /// <summary>
    /// True when the Monitoring page's status panel is expanded, recognised by its wide red Go Back button. Pass the
    /// window's size when it is taller than the capture (the button is measured from the window's bottom).
    /// </summary>
    public static bool IsPanelExpanded(Bitmap frame, double scale, Size? window = null) =>
        GoBackSamples.All(spot => Near(Sample(frame, spot, scale, window), ButtonRed, 25));

    /// <summary>
    /// True when the expanded status panel's 5th log line has its status icon ("Schedule Completed" after a clean
    /// run), i.e. the test ran to the end. Red counts too: a run with errors logs red entries. Only meaningful on
    /// the Monitoring page with the panel expanded.
    /// </summary>
    public static bool IsFinished(Bitmap frame, double scale) =>
        Count(frame, FromRight(FinishedIcon, frame.Size, scale), c => Near(c, Green, 35) || IsRed(c)) >= (int)(20 * scale * scale);

    /// <summary>
    /// True when the status dots are mostly red instead of green (OCCT found VRAM errors). Only meaningful on the
    /// Monitoring page with the panel expanded (elsewhere the area holds other red elements).
    /// </summary>
    public static bool HasErrors(Bitmap frame, double scale)
    {
        var area = FromRight(StatusDots, frame.Size, scale);
        var green = Count(frame, area, c => Near(c, Green, 35));
        var red = Count(frame, area, IsRed);
        return red > green;
    }

    private static bool IsRed(Color c) => c.R > 150 && c.G < 90 && c.B < 90;

    /// <summary>
    /// The saved area: from the hardware bar's last separator (the one before the GPU section) to the right edge,
    /// below the title bar. The separator is found by its colour because its position depends on the CPU and memory
    /// text; when it cannot be found, the crop starts where it sits on a 1525-wide window.
    /// </summary>
    public static Rectangle CropArea(Bitmap frame, double scale)
    {
        var left = FindGpuSeparator(frame, scale)
                   ?? Math.Max(0, frame.Width - (int)Math.Round(FallbackSeparatorFromRight * scale));
        var top = (int)Math.Round(TitleBarHeight * scale);
        return Rectangle.FromLTRB(left, top, frame.Width, frame.Height);
    }

    /// <summary>
    /// The hardware bar's scroll thumb (left and right x), or null when the bar fits and shows no scroll bar. The thumb
    /// is a grey (105,105,108) strip on the bar's bottom row; the track has the bar's own colour.
    /// </summary>
    public static (int Left, int Right)? FindScrollThumb(Bitmap frame, double scale)
    {
        var y = Math.Min(frame.Height - 1, (int)Math.Round(ScrollBarRow * scale));
        var minRun = (int)Math.Round(MinThumbRun * scale);
        int? left = null;
        int? right = null;
        var run = 0;

        for (var x = 0; x < frame.Width; x++)
        {
            if (Near(PixelReader.Of(frame).GetPixel(x, y), Thumb, 10))
            {
                run++;
                if (run == minRun)
                {
                    left ??= x - minRun + 1;
                    right = x;
                }
                else if (run > minRun)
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
    /// end (16 units from the window edge, like its left end).
    /// </summary>
    public static bool IsBarScrolledRight(Bitmap frame, double scale) =>
        FindScrollThumb(frame, scale) is not { } thumb ||
        thumb.Right >= frame.Width - (int)Math.Round(ScrollTrackMargin * scale) - (int)Math.Round(4 * scale);

    /// <summary>x of the rightmost dark separator line in the hardware bar, or null.</summary>
    public static int? FindGpuSeparator(Bitmap frame, double scale)
    {
        var top = (int)Math.Round(BarTop * scale);
        var bottom = Math.Min(frame.Height - 1, (int)Math.Round(BarBottom * scale));
        var rows = Enumerable.Range(0, 11).Select(i => top + (bottom - top) * i / 10).ToList();
        int? best = null;

        // Whole width: once the bar is scrolled right, the GPU section's separator can sit far to the left.
        for (var x = 2; x < frame.Width - 4; x++)
        {
            // A separator column is dark with bar colour on both sides, in most sampled rows (the overlay of other
            // tools may cover a few).
            var hits = rows.Count(y => IsSeparatorAt(frame, x, y));
            if (hits >= rows.Count / 2)
                best = x;
        }

        return best;
    }

    /// <summary>
    /// True when a separator line starts at <paramref name="x"/> on row <paramref name="y"/>: bar colour just left of
    /// it, then 2 to 4 pixels of separator colour (2 at 100%, 3 at 150%; at in-between scales such as 125% an edge pixel
    /// can be a blend of separator and bar colour), then bar colour again.
    /// </summary>
    private static bool IsSeparatorAt(Bitmap frame, int x, int y)
    {
        if (!Near(PixelReader.Of(frame).GetPixel(x - 1, y), Bar, 6))
            return false;

        var solid = 0;
        for (var k = 0; k <= 4 && x + k < frame.Width; k++)
        {
            var c = PixelReader.Of(frame).GetPixel(x + k, y);
            if (Near(c, Bar, 6))
                return k >= 2 && solid >= 1;
            if (Near(c, Separator, 8))
                solid++;
            else if (!IsBetween(c, Separator, Bar))
                return false;
        }

        return false;
    }

    private static bool IsBetween(Color c, Color a, Color b)
    {
        static bool In(int v, int p, int q) => v >= Math.Min(p, q) - 4 && v <= Math.Max(p, q) + 4;
        return In(c.R, a.R, b.R) && In(c.G, a.G, b.G) && In(c.B, a.B, b.B);
    }

    private static Color Sample(Bitmap frame, Spot spot, double scale, Size? window = null)
    {
        var p = Resolve(spot, window ?? frame.Size, scale);
        return PixelReader.Of(frame).GetPixel(Math.Clamp(p.X, 0, frame.Width - 1), Math.Clamp(p.Y, 0, frame.Height - 1));
    }

    private static int Count(Bitmap frame, Rectangle area, Func<Color, bool> match)
    {
        var count = 0;
        for (var y = Math.Max(0, area.Top); y < Math.Min(frame.Height, area.Bottom); y++)
        for (var x = Math.Max(0, area.Left); x < Math.Min(frame.Width, area.Right); x++)
        {
            if (match(PixelReader.Of(frame).GetPixel(x, y)))
                count++;
        }

        return count;
    }

    private static bool Near(Color c, Color target, int tolerance) =>
        Math.Abs(c.R - target.R) <= tolerance && Math.Abs(c.G - target.G) <= tolerance && Math.Abs(c.B - target.B) <= tolerance;
}
