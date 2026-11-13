using System.Drawing;
using GpuBenchRunner.Core.FurMark;

namespace GpuBenchRunner.Core.Tests.Steps;

public class FurMarkPanelTests
{
    private static readonly Color Title = Color.FromArgb(204, 102, 0);
    private static readonly Color Grey = Color.FromArgb(204, 204, 204);
    private static readonly Color Fur = Color.FromArgb(150, 80, 20);
    private static readonly Color Logo = Color.FromArgb(255, 227, 2);

    private static int S(int units, double scale) => (int)Math.Round(units * scale);

    /// <summary>
    /// A FurMark window: fur everywhere, the panel title bar at <paramref name="titleTop"/> with a white "▼" in it,
    /// grey text lines at the given rows (each 12 units tall), and the yellow FURMARK logo at the bottom left.
    /// </summary>
    private static Bitmap Frame(double scale, int width, int height, int panelWidth, int titleTop, int[] textRows, Action<Graphics>? extra = null)
    {
        var bitmap = new Bitmap(width, height);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Fur);
        using (var title = new SolidBrush(Title))
            g.FillRectangle(title, 0, titleTop, panelWidth, S(30, scale));
        g.FillRectangle(Brushes.White, S(8, scale), titleTop + S(8, scale), S(14, scale), S(14, scale)); // "▼"
        using (var grey = new SolidBrush(Grey))
        {
            foreach (var row in textRows)
                g.FillRectangle(grey, S(8, scale), row, panelWidth / 2, S(12, scale));
        }

        using (var logo = new SolidBrush(Logo))
            g.FillRectangle(logo, 10, height - S(60, scale), S(250, scale), S(50, scale));
        extra?.Invoke(g);
        return bitmap;
    }

    [Theory]
    [InlineData(1.0, 360)]
    [InlineData(1.5, 540)]
    public void Panel_runs_from_below_its_title_bar_to_its_last_line(double scale, int panelWidth)
    {
        var titleTop = S(17, scale);
        // Lines up to 59 units apart (the gap before a GPU header); the last one ends the panel.
        int[] rows = [S(60, scale), S(90, scale), S(130, scale), S(190, scale), S(249, scale), S(280, scale), S(400, scale) - S(51, scale), S(400, scale)];
        using var frame = Frame(scale, S(1280, scale), S(720, scale), panelWidth, titleTop, rows);

        var panel = OptionalPanel(frame, scale);

        var lastRow = rows[^1] + S(12, scale) - 1;
        Assert.Equal(Rectangle.FromLTRB(0, titleTop + S(30, scale), panelWidth, lastRow + 1 + S(8, scale)), panel);
    }

    [Fact]
    public void Grey_text_after_a_long_gap_is_not_part_of_the_panel()
    {
        // A graph legend or anything else further down in the panel's columns.
        using var frame = Frame(1.0, 1280, 720, 360, 17, [60, 90, 120], g => g.FillRectangle(new SolidBrush(Grey), 20, 400, 100, 12));

        var panel = OptionalPanel(frame, 1.0);

        Assert.Equal(120 + 12 + 8, panel!.Value.Bottom);
    }

    [Fact]
    public void An_orange_Windows_title_bar_above_the_client_area_is_skipped()
    {
        // The Windows accent colour can be orange too: the search starts at the client area.
        using var frame = Frame(1.0, 1280, 720, 360, 40, [80, 100], g => g.FillRectangle(new SolidBrush(Title), 0, 0, 1280, 30));

        var panel = FurMarkPanel.Find(frame, clientTop: 31, 1.0);

        Assert.Equal(new Rectangle(0, 70, 360, 100 + 12 + 8 - 70), panel);
    }

    [Fact]
    public void A_bar_as_wide_as_the_window_is_not_the_panel()
    {
        using var frame = Frame(1.0, 1280, 720, 1280, 17, [60, 90]);

        Assert.Null(OptionalPanel(frame, 1.0));
    }

    [Fact]
    public void No_title_bar_means_no_panel()
    {
        using var frame = new Bitmap(1280, 720);
        using (var g = Graphics.FromImage(frame))
            g.Clear(Fur);

        Assert.Null(OptionalPanel(frame, 1.0));
    }

    [Fact]
    public void A_panel_with_no_text_is_not_trusted()
    {
        using var frame = Frame(1.0, 1280, 720, 360, 17, []);

        Assert.Null(OptionalPanel(frame, 1.0));
    }

    private static Rectangle? OptionalPanel(Bitmap frame, double scale) => FurMarkPanel.Find(frame, clientTop: 0, scale);
}
