using System.Drawing;
using GpuBenchRunner.Core.Occt;

namespace GpuBenchRunner.Core.Tests.Steps;

/// <summary>
/// OCCT's positions and pixel checks on drawn frames (no real screenshots in the repo): the 1525x900 reference
/// window at 100%, and a maximized 1920x1020 window at 150% (a 1080p TV).
/// </summary>
public class OcctLayoutTests
{
    private static readonly Color Background = Color.FromArgb(22, 22, 25);
    private static readonly Color Green = Color.FromArgb(79, 182, 58);
    private static readonly Color DimGreen = Color.FromArgb(44, 83, 38);
    private static readonly Color Red = Color.FromArgb(230, 40, 40);
    private static readonly Color Bar = Color.FromArgb(48, 48, 53);
    private static readonly Color Separator = Color.FromArgb(25, 26, 32);
    private static readonly Color Thumb = Color.FromArgb(105, 105, 108);

    /// <summary>An OCCT-like frame: dark background and the hardware bar (35..145 units) drawn at <paramref name="scale"/>.</summary>
    private static Bitmap Frame(Action<Graphics>? draw = null, int width = 1525, int height = 900, double scale = 1.0)
    {
        var bmp = new Bitmap(width, height);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Background);
        Fill(g, Bar, 0, S(35, scale), width, S(110, scale));
        draw?.Invoke(g);
        return bmp;
    }

    private static int S(int units, double scale) => (int)Math.Round(units * scale);

    private static void Fill(Graphics g, Color color, int x, int y, int w, int h)
    {
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, x, y, w, h);
    }

    [Theory]
    [InlineData(1.0, 1525, 900)]
    [InlineData(1.5, 1920, 1020)]
    public void Spots_follow_the_edge_they_are_anchored_to(double scale, int width, int height)
    {
        var window = new Size(width, height);

        Assert.Equal(new Point(S(85, scale), S(195, scale)), OcctLayout.Resolve(OcctLayout.StabilityTest, window, scale));
        Assert.Equal(new Point(S(253, scale), height - S(31, scale)), OcctLayout.Resolve(OcctLayout.Start, window, scale));
        Assert.Equal(new Point(width / 2, height / 2 + S(312, scale)), OcctLayout.Resolve(OcctLayout.PopupStart, window, scale));
        Assert.Equal(new Point(width - S(325, scale), S(90, scale)), OcctLayout.Resolve(OcctLayout.HardwareBar, window, scale));
        Assert.Equal(new Point(width - S(214, scale), (S(145, scale) + height) / 2), OcctLayout.Resolve(OcctLayout.ExpandPanel, window, scale));
    }

    [Fact]
    public void Reference_window_positions_match_the_measured_ones()
    {
        var window = new Size(1525, 900);

        Assert.Equal(new Point(253, 869), OcctLayout.Resolve(OcctLayout.Start, window, 1.0));
        Assert.Equal(new Point(762, 762), OcctLayout.Resolve(OcctLayout.PopupStart, window, 1.0));
        Assert.Equal(new Point(1311, 522), OcctLayout.Resolve(OcctLayout.ExpandPanel, window, 1.0));
        Assert.Equal(new Point(1200, 90), OcctLayout.Resolve(OcctLayout.HardwareBar, window, 1.0));
    }

    [Theory]
    [InlineData(1.0, 1525, 900)]
    [InlineData(1.5, 1920, 1020)]
    public void Popup_states_are_read_from_its_START_button(double scale, int width, int height)
    {
        var button = new Rectangle(width / 2 - S(110, scale), height / 2 + S(290, scale), S(220, scale), S(45, scale));

        using (var none = Frame(width: width, height: height, scale: scale))
            Assert.Equal(OcctPopup.None, OcctLayout.ReadPopup(none, scale));
        using (var countdown = Frame(g => Fill(g, DimGreen, button.X, button.Y, button.Width, button.Height), width, height, scale))
            Assert.Equal(OcctPopup.Countdown, OcctLayout.ReadPopup(countdown, scale));
        using (var enabled = Frame(g => Fill(g, Green, button.X, button.Y, button.Width, button.Height), width, height, scale))
            Assert.Equal(OcctPopup.StartEnabled, OcctLayout.ReadPopup(enabled, scale));
    }

    [Fact]
    public void Popup_is_read_relative_to_the_window_when_the_capture_is_cut_off()
    {
        // At 150% OCCT's minimum height makes the window 1057 px on a 1020 px usable screen: the capture is cut at
        // 1020 but the pop-up is centred in the 1057 px window.
        var window = new Size(1920, 1057);
        var button = new Rectangle(960 - 165, 1057 / 2 + 435, 330, 67);
        using var frame = Frame(g => Fill(g, Green, button.X, button.Y, button.Width, button.Height), 1920, 1020, 1.5);

        Assert.Equal(OcctPopup.StartEnabled, OcctLayout.ReadPopup(frame, 1.5, window));
    }

    [Theory]
    [InlineData(1.0, 1525, 900)]
    [InlineData(1.25, 1906, 1032)]
    [InlineData(1.5, 1920, 1020)]
    public void Finished_needs_the_fifth_log_icon_green_or_red(double scale, int width, int height)
    {
        // Icon 513..497 units from the right edge, 486..502 from the top.
        void Icon(Graphics g, Color c) => Fill(g, c, width - S(513, scale), S(486, scale), S(16, scale), S(16, scale));

        using (var running = Frame(width: width, height: height, scale: scale))
            Assert.False(OcctLayout.IsFinished(running, scale));
        using (var done = Frame(g => Icon(g, Green), width, height, scale))
            Assert.True(OcctLayout.IsFinished(done, scale));
        using (var doneWithErrors = Frame(g => Icon(g, Red), width, height, scale))
            Assert.True(OcctLayout.IsFinished(doneWithErrors, scale));
    }

    [Theory]
    [InlineData(1.0, 1525, 900)]
    [InlineData(1.25, 1906, 1032)]
    [InlineData(1.5, 1920, 1020)]
    public void Errors_are_red_status_dots(double scale, int width, int height)
    {
        void Dots(Graphics g, Color c) => Fill(g, c, width - S(486, scale), S(178, scale), S(44, scale), S(8, scale));

        using (var clean = Frame(g => Dots(g, Green), width, height, scale))
            Assert.False(OcctLayout.HasErrors(clean, scale));
        using (var errors = Frame(g => Dots(g, Red), width, height, scale))
            Assert.True(OcctLayout.HasErrors(errors, scale));
    }

    [Theory]
    [InlineData(1.0, 1525, 900, 900)]
    [InlineData(1.25, 1906, 1032, 1032)]
    [InlineData(1.5, 1920, 1020, 1057)] // OCCT's minimum height pushes the window's bottom under the taskbar
    public void Expanded_panel_is_recognised_by_its_go_back_button(double scale, int width, int frameHeight, int windowHeight)
    {
        var window = new Size(width, windowHeight);
        // Expanded: a wide red Go Back button 520..10 units from the right, 55..10 from the bottom, with white text.
        void GoBack(Graphics g)
        {
            Fill(g, ButtonRed, width - S(520, scale), windowHeight - S(55, scale), S(510, scale), S(45, scale));
            Fill(g, Color.White, width - S(300, scale), windowHeight - S(40, scale), S(80, scale), S(12, scale));
        }

        // Collapsed: a slim column with a small red close button 200..40 units from the right; charts to its left.
        void Collapsed(Graphics g)
        {
            Fill(g, Color.FromArgb(9, 80, 159), 0, 0, width - S(220, scale), windowHeight);
            Fill(g, ButtonRed, width - S(200, scale), windowHeight - S(55, scale), S(160, scale), S(45, scale));
        }

        using (var expanded = Frame(GoBack, width, frameHeight, scale))
            Assert.True(OcctLayout.IsPanelExpanded(expanded, scale, window));
        using (var collapsed = Frame(Collapsed, width, frameHeight, scale))
            Assert.False(OcctLayout.IsPanelExpanded(collapsed, scale, window));
        using (var blank = Frame(width: width, height: frameHeight, scale: scale))
            Assert.False(OcctLayout.IsPanelExpanded(blank, scale, window));
    }

    private static readonly Color ButtonRed = Color.FromArgb(206, 37, 46);

    [Theory]
    [InlineData(850, 1.0, 1525, 900, 2)]
    [InlineData(912, 1.0, 1525, 900, 2)] // a longer CPU name pushes the GPU section right
    [InlineData(1245, 1.5, 1920, 1020, 3)] // 150%: the separator line is 3 px wide
    public void Crop_starts_at_the_last_bar_separator_below_the_title_bar(int separatorX, double scale, int width, int height, int lineWidth)
    {
        using var frame = Frame(g =>
        {
            Fill(g, Separator, S(533, scale), S(45, scale), lineWidth, S(90, scale)); // CPU | memory
            Fill(g, Separator, separatorX, S(45, scale), lineWidth, S(90, scale)); // memory | GPU
        }, width, height, scale);

        Assert.Equal(separatorX, OcctLayout.FindGpuSeparator(frame, scale));
        Assert.Equal(Rectangle.FromLTRB(separatorX, S(35, scale), width, height), OcctLayout.CropArea(frame, scale));
    }

    [Theory]
    [InlineData(true, false)] // 2 solid px then a blended edge
    [InlineData(false, true)] // blended edge then 2 solid px
    [InlineData(true, true)] // blended on both sides
    public void Separator_with_a_blended_edge_at_125_percent_is_found(bool blendRight, bool blendLeft)
    {
        const double scale = 1.25;
        var blend = Color.FromArgb(36, 37, 42); // halfway between the separator and the bar
        var x = 1200;
        using var frame = Frame(g =>
        {
            if (blendLeft)
                Fill(g, blend, x++, S(45, scale), 1, S(90, scale));
            Fill(g, Separator, x, S(45, scale), 2, S(90, scale));
            if (blendRight)
                Fill(g, blend, x + 2, S(45, scale), 1, S(90, scale));
        }, 1906, 1032, scale);

        Assert.Equal(1200, OcctLayout.FindGpuSeparator(frame, scale)); // where the line starts, blended or not
    }

    [Fact]
    public void A_dark_band_wider_than_a_separator_is_not_one()
    {
        using var frame = Frame(g => Fill(g, Separator, 1200, 45, 6, 90));

        Assert.Null(OcctLayout.FindGpuSeparator(frame, 1.0));
    }

    [Fact]
    public void Separator_is_found_far_left_after_the_bar_scrolled()
    {
        using var frame = Frame(g => Fill(g, Separator, 120, 45, 2, 90), width: 1100);

        Assert.Equal(120, OcctLayout.FindGpuSeparator(frame, 1.0));
    }

    [Theory]
    [InlineData(1.0, 1525, 900)]
    [InlineData(1.5, 1920, 1020)]
    public void Missing_separator_falls_back_to_its_usual_distance_from_the_right(double scale, int width, int height)
    {
        using var frame = Frame(width: width, height: height, scale: scale);

        Assert.Null(OcctLayout.FindGpuSeparator(frame, scale));
        Assert.Equal(width - S(675, scale), OcctLayout.CropArea(frame, scale).Left);
    }

    [Fact]
    public void A_bar_that_fits_has_no_scroll_thumb_and_counts_as_scrolled_right()
    {
        using var frame = Frame();

        Assert.Null(OcctLayout.FindScrollThumb(frame, 1.0));
        Assert.True(OcctLayout.IsBarScrolledRight(frame, 1.0));
    }

    [Theory]
    [InlineData(16, 820, false, 1.0, 1100)] // overflowing bar at its left end (OCCT at 1100 px)
    [InlineData(279, 1083, true, 1.0, 1100)] // after scrolling: thumb at the track's right end
    [InlineData(150, 954, false, 1.0, 1100)] // part way
    [InlineData(24, 1300, false, 1.5, 1920)] // 150%: thumb at the left end
    [InlineData(600, 1896, true, 1.5, 1920)] // 150%: at the right end (24 px margin)
    public void Scroll_thumb_shows_whether_the_bar_reached_its_right_end(int left, int right, bool scrolledRight, double scale, int width)
    {
        using var frame = Frame(g => Fill(g, Thumb, left, S(137, scale), right - left + 1, S(7, scale)), width, 900, scale);

        Assert.Equal((left, right), OcctLayout.FindScrollThumb(frame, scale));
        Assert.Equal(scrolledRight, OcctLayout.IsBarScrolledRight(frame, scale));
    }
}
