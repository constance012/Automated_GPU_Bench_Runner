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

    /// <summary>A 1920x1080 frame with Heaven's dialog: 2 px light edge, 8 px dark frame, slate panel.</summary>
    private static Bitmap DrawFrame(Rectangle? dialog)
    {
        var bmp = new Bitmap(1920, 1080);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Scene);
        if (dialog is { } d)
        {
            using var edge = new SolidBrush(Edge);
            using var frame = new SolidBrush(Frame);
            using var panel = new SolidBrush(Panel);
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
}
