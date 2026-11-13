using System.Drawing;
using GpuBenchRunner.Core.Occt;

namespace GpuBenchRunner.Core.Tests.Steps;

/// <summary>OCCT's pixel checks on drawn 1525x900 frames (no real screenshots in the repo).</summary>
public class OcctLayoutTests
{
    private static readonly Color Background = Color.FromArgb(22, 22, 25);
    private static readonly Color Green = Color.FromArgb(79, 182, 58);
    private static readonly Color DimGreen = Color.FromArgb(44, 83, 38);
    private static readonly Color Red = Color.FromArgb(230, 40, 40);
    private static readonly Color Bar = Color.FromArgb(48, 48, 53);
    private static readonly Color Separator = Color.FromArgb(25, 26, 32);

    private static Bitmap Frame(Action<Graphics>? draw = null, int width = 1525, int height = 900)
    {
        var bmp = new Bitmap(width, height);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Background);
        using (var bar = new SolidBrush(Bar))
            g.FillRectangle(bar, 0, 35, width, 110);
        draw?.Invoke(g);
        return bmp;
    }

    private static void Fill(Graphics g, Color color, int x, int y, int w, int h)
    {
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, x, y, w, h);
    }

    [Fact]
    public void Popup_states_are_read_from_its_START_button()
    {
        using (var none = Frame())
            Assert.Equal(OcctPopup.None, OcctLayout.ReadPopup(none));
        using (var countdown = Frame(g => Fill(g, DimGreen, 650, 740, 220, 45)))
            Assert.Equal(OcctPopup.Countdown, OcctLayout.ReadPopup(countdown));
        using (var enabled = Frame(g => Fill(g, Green, 650, 740, 220, 45)))
            Assert.Equal(OcctPopup.StartEnabled, OcctLayout.ReadPopup(enabled));
    }

    [Fact]
    public void Finished_needs_the_fifth_log_icon_green_or_red()
    {
        using (var running = Frame())
            Assert.False(OcctLayout.IsFinished(running));
        using (var done = Frame(g => Fill(g, Green, 1012, 486, 16, 16)))
            Assert.True(OcctLayout.IsFinished(done));
        using (var doneWithErrors = Frame(g => Fill(g, Red, 1012, 486, 16, 16)))
            Assert.True(OcctLayout.IsFinished(doneWithErrors));
    }

    [Fact]
    public void Errors_are_red_status_dots()
    {
        using (var clean = Frame(g => Fill(g, Green, 1039, 178, 44, 8)))
            Assert.False(OcctLayout.HasErrors(clean));
        using (var errors = Frame(g => Fill(g, Red, 1039, 178, 44, 8)))
            Assert.True(OcctLayout.HasErrors(errors));
    }

    [Fact]
    public void Collapsed_panel_shows_chart_teal()
    {
        using (var collapsed = Frame(g => Fill(g, Color.FromArgb(18, 77, 99), 1100, 250, 150, 100)))
            Assert.True(OcctLayout.IsPanelCollapsed(collapsed));
        using (var expanded = Frame())
            Assert.False(OcctLayout.IsPanelCollapsed(expanded));
    }

    [Theory]
    [InlineData(850)]
    [InlineData(912)] // a longer CPU name pushes the GPU section right
    public void Crop_starts_at_the_last_bar_separator_below_the_title_bar(int separatorX)
    {
        using var frame = Frame(g =>
        {
            Fill(g, Separator, 533, 45, 2, 90); // CPU | memory
            Fill(g, Separator, separatorX, 45, 2, 90); // memory | GPU
        });

        Assert.Equal(separatorX, OcctLayout.FindGpuSeparator(frame));
        Assert.Equal(Rectangle.FromLTRB(separatorX, 35, 1525, 900), OcctLayout.CropArea(frame));
    }

    [Fact]
    public void Separator_is_found_far_left_after_the_bar_scrolled()
    {
        using var frame = Frame(g => Fill(g, Separator, 120, 45, 2, 90), width: 1100);

        Assert.Equal(120, OcctLayout.FindGpuSeparator(frame));
    }

    [Fact]
    public void A_bar_that_fits_has_no_scroll_thumb_and_counts_as_scrolled_right()
    {
        using var frame = Frame();

        Assert.Null(OcctLayout.FindScrollThumb(frame));
        Assert.True(OcctLayout.IsBarScrolledRight(frame));
    }

    [Theory]
    [InlineData(16, 820, false)] // overflowing bar at its left end (OCCT at 1100 px)
    [InlineData(279, 1083, true)] // after scrolling: thumb at the track's right end
    [InlineData(150, 954, false)] // part way
    public void Scroll_thumb_shows_whether_the_bar_reached_its_right_end(int left, int right, bool scrolledRight)
    {
        using var frame = Frame(g => Fill(g, Color.FromArgb(105, 105, 108), left, 137, right - left + 1, 7), width: 1100);

        Assert.Equal((left, right), OcctLayout.FindScrollThumb(frame));
        Assert.Equal(scrolledRight, OcctLayout.IsBarScrolledRight(frame));
    }

    [Fact]
    public void Missing_separator_falls_back_to_its_usual_place()
    {
        using var frame = Frame();

        Assert.Null(OcctLayout.FindGpuSeparator(frame));
        Assert.Equal(850, OcctLayout.CropArea(frame).Left);
    }

    [Fact]
    public void Positions_scale_with_the_window()
    {
        Assert.Equal(new Point(253, 869), OcctLayout.Scale(OcctLayout.Start, new Size(1525, 900)));
        Assert.Equal(new Point(379, 1303), OcctLayout.Scale(OcctLayout.Start, new Size(2287, 1350)));
    }
}
