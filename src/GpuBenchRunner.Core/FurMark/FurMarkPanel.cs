using System.Drawing;
using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.FurMark;

/// <summary>
/// Finds FurMark 2's "Demo monitor" side panel in a capture, so the saved PNG holds only what proves the run: elapsed
/// time, FPS, and each GPU's temperature, hotspot, usage and VRAM.
/// </summary>
/// <remarks>
/// The panel is an overlay drawn in the 3D view: an orange (204,102,0) title bar at the top left whose width is the
/// panel's, over a darkened see-through background that runs further down than the text. Its text is plain grey
/// (204,204,204) or white, while the fur behind it is orange and brown, so the panel ends after its last grey line.
/// Lines inside the panel are at most ~60 px apart (the gap before a GPU header, at 150%); a longer gap means the end.
/// </remarks>
public static class FurMarkPanel
{
    private static readonly Color TitleOrange = Color.FromArgb(204, 102, 0);

    private const int TitleSearchHeight = 150;
    private const int TitleSampleX = 4;
    private const int MinPanelWidth = 150;
    private const int EndGap = 80;
    private const int BottomMargin = 8;

    /// <summary>
    /// The panel below its title bar, down to its last line of text plus a small margin; null when no panel title bar is
    /// found. <paramref name="clientTop"/> is where FurMark's own window content starts in the frame (below the Windows
    /// title bar, which may be orange too); <paramref name="scale"/> is the display scale (1.5 at 150%).
    /// </summary>
    public static Rectangle? Find(Bitmap frame, int clientTop, double scale)
    {
        var searchEnd = Math.Min(frame.Height, clientTop + (int)Math.Round(TitleSearchHeight * scale));
        int? titleTop = null;
        var titleBottom = -1;
        for (var y = Math.Max(0, clientTop); y < searchEnd; y++)
        {
            if (IsTitle(PixelReader.Of(frame).GetPixel(Math.Min(TitleSampleX, frame.Width - 1), y)))
            {
                titleTop ??= y;
                titleBottom = y;
            }
            else if (titleTop is not null)
            {
                break;
            }
        }

        if (titleTop is not { } top)
            return null;

        // The title text ("▼ Demo monitor") sits in the middle of the bar: measure on its top row, above the glyphs.
        var row = Math.Min(top + 1, titleBottom);
        var left = 0;
        while (left < frame.Width && !IsTitle(PixelReader.Of(frame).GetPixel(left, row)))
            left++;
        var right = left;
        while (right < frame.Width && IsTitle(PixelReader.Of(frame).GetPixel(right, row)))
            right++;

        // A bar as wide as the window is not the panel's (e.g. an orange Windows title bar).
        if (right - left < MinPanelWidth * scale || right - left > frame.Width * 0.6)
            return null;

        var contentTop = titleBottom + 1;
        var lastText = LastTextRow(frame, left, right, contentTop, scale);
        if (lastText is not { } last)
            return null;

        var bottom = Math.Min(frame.Height, last + 1 + (int)Math.Round(BottomMargin * scale));
        return Rectangle.FromLTRB(left, contentTop, right, bottom);
    }

    /// <summary>The last row with grey text in the panel, stopping at the first gap longer than the panel ever has.</summary>
    private static int? LastTextRow(Bitmap frame, int left, int right, int top, double scale)
    {
        var endGap = (int)Math.Round(EndGap * scale);
        int? last = null;
        for (var y = top; y < frame.Height; y++)
        {
            if (HasText(frame, left, right, y))
                last = y;
            else if (last is { } l && y - l > endGap)
                break;
        }

        return last;
    }

    private static bool HasText(Bitmap frame, int left, int right, int y)
    {
        var count = 0;
        for (var x = left + 2; x < right - 2; x++)
        {
            if (IsText(PixelReader.Of(frame).GetPixel(x, y)) && ++count >= 2)
                return true;
        }

        return false;
    }

    /// <summary>Panel text is plain grey or white; the fur and the FurMark logo are coloured.</summary>
    private static bool IsText(Color c) =>
        c.R >= 180 && Math.Abs(c.R - c.G) <= 6 && Math.Abs(c.G - c.B) <= 6;

    private static bool IsTitle(Color c) =>
        Math.Abs(c.R - TitleOrange.R) <= 10 && Math.Abs(c.G - TitleOrange.G) <= 10 && c.B <= 10;
}
