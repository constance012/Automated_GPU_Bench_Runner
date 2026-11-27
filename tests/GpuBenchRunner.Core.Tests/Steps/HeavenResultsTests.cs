using System.Drawing;
using GpuBenchRunner.Core.Heaven;

namespace GpuBenchRunner.Core.Tests.Steps;

/// <summary>Results-dialog detection on drawn frames (no real screenshots in the repo).</summary>
public class HeavenResultsTests
{
    private static readonly Color Scene = Color.FromArgb(120, 150, 190);
    private static readonly Color Edge = Color.FromArgb(80, 105, 121);
    private static readonly Color Frame = Color.FromArgb(22, 37, 48);
    private static readonly Color Panel = Color.FromArgb(48, 75, 92);

    /// <summary>
    /// A 1920x1080 frame with Heaven's dialog: 2 px light edge, 8 px dark frame, slate panel, its colours at
    /// <paramref name="brightness"/> times the bench's.
    /// </summary>
    private static Bitmap DrawFrame(Rectangle? dialog, double brightness = 1.0)
    {
        var bmp = new Bitmap(1920, 1080);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Scene);
        if (dialog is { } d)
        {
            using var edge = new SolidBrush(Dim(Edge, brightness));
            using var frame = new SolidBrush(Dim(Frame, brightness));
            using var panel = new SolidBrush(Dim(Panel, brightness));
            g.FillRectangle(edge, d);
            g.FillRectangle(frame, Rectangle.Inflate(d, -2, -2));
            g.FillRectangle(panel, Rectangle.Inflate(d, -10, -10));
            using var text = new SolidBrush(Color.White);
            g.FillRectangle(text, d.Left + 100, d.Top + 200, d.Width - 200, 20); // a line of "text" across the centre
        }

        return bmp;
    }

    [Theory]
    [InlineData(588, 296, 745, 489)]
    [InlineData(500, 300, 920, 489)] // longer GPU name, wider dialog
    public void Dialog_is_found_with_its_outer_edge(int x, int y, int w, int h)
    {
        var dialog = new Rectangle(x, y, w, h);
        using var frame = DrawFrame(dialog);

        var found = HeavenResults.FindDialog(frame);

        Assert.NotNull(found);
        Assert.InRange(Math.Abs(found!.Value.Left - dialog.Left), 0, 1);
        Assert.InRange(Math.Abs(found.Value.Right - dialog.Right), 0, 1);
        Assert.InRange(Math.Abs(found.Value.Top - dialog.Top), 0, 1);
        Assert.InRange(Math.Abs(found.Value.Bottom - dialog.Bottom), 0, 1);
    }

    // The bench draws the dialog at full brightness; a 1440p PC behind a Parsec virtual display drew it at about 45 %.
    [Theory]
    [InlineData(1.0)]
    [InlineData(0.45)]
    [InlineData(0.32)]
    [InlineData(1.15)]
    public void Dialog_is_found_whatever_its_brightness(double brightness)
    {
        var dialog = new Rectangle(588, 321, 746, 490);
        using var frame = DrawFrame(dialog, brightness);

        var found = HeavenResults.FindDialog(frame);

        Assert.NotNull(found);
        Assert.InRange(Math.Abs(found!.Value.Left - dialog.Left), 0, 1);
        Assert.InRange(Math.Abs(found.Value.Bottom - dialog.Bottom), 0, 1);
    }

    [Fact]
    public void The_dimmed_colours_measured_on_the_1440p_PC_are_found()
    {
        // Band (10,16,21) and panel (21,33,40) as captured there, over the dimmed scene behind the dialog.
        using var frame = new Bitmap(1920, 1080);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.FromArgb(85, 64, 47));
            using var band = new SolidBrush(Color.FromArgb(10, 16, 21));
            using var panel = new SolidBrush(Color.FromArgb(21, 33, 40));
            g.FillRectangle(band, 588, 321, 746, 490);
            g.FillRectangle(panel, Rectangle.Inflate(new Rectangle(588, 321, 746, 490), -10, -10));
        }

        Assert.NotNull(HeavenResults.FindDialog(frame));
    }

    [Fact]
    public void No_dialog_means_null()
    {
        using var frame = DrawFrame(null);
        Assert.Null(HeavenResults.FindDialog(frame));
    }

    [Fact]
    public void A_dark_box_without_the_slate_panel_is_not_the_dialog()
    {
        using var frame = new Bitmap(1920, 1080);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Scene);
            using var dark = new SolidBrush(Frame);
            g.FillRectangle(dark, 600, 300, 700, 480);
        }

        Assert.Null(HeavenResults.FindDialog(frame));
    }

    [Fact]
    public void Crop_adds_a_15px_margin_and_reaches_up_to_the_given_top()
    {
        var crop = HeavenResults.CropArea(new Rectangle(588, 321, 746, 490), new Size(1922, 1107), top: 31);

        Assert.Equal(Rectangle.FromLTRB(573, 31, 1349, 826), crop);
    }

    [Fact]
    public void Crop_stays_inside_the_frame()
    {
        var crop = HeavenResults.CropArea(new Rectangle(5, 300, 1910, 770), new Size(1920, 1066), top: -20);

        Assert.Equal(Rectangle.FromLTRB(0, 0, 1920, 1066), crop);
    }

    private static Color Dim(Color c, double k) =>
        Color.FromArgb(Math.Min(255, (int)Math.Round(c.R * k)), Math.Min(255, (int)Math.Round(c.G * k)), Math.Min(255, (int)Math.Round(c.B * k)));
}
