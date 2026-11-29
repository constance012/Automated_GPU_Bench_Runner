using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.Tests.Capture;

public sealed class WindowCaptureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Screen_sized_window_is_clipped_to_the_work_area()
    {
        // FurMark at 1920x1080 on a 1080p monitor with a 40 px taskbar: title bar 10 px above the screen.
        var window = System.Drawing.Rectangle.FromLTRB(-1, -10, 1921, 1093);
        var workArea = System.Drawing.Rectangle.FromLTRB(0, 0, 1920, 1040);

        Assert.Equal(workArea, WindowCapture.ClipToWorkArea(window, workArea));
    }

    [Fact]
    public void Window_inside_the_work_area_is_unchanged()
    {
        var window = new System.Drawing.Rectangle(100, 100, 400, 500);

        Assert.Equal(window, WindowCapture.ClipToWorkArea(window, new System.Drawing.Rectangle(0, 0, 1920, 1040)));
        Assert.Equal(window, WindowCapture.ClipToWorkArea(window, null));
    }

    [Theory]
    // OCCT's 1525x900 at 100% on a 1440p screen: kept as is, centred.
    [InlineData(1525, 900, 0, 0, 2560, 1400, 517, 250, 1525, 900)]
    // 1525x900 at 150% (2287x1350) on a 1080p TV: shrunk to the usable area.
    [InlineData(2287, 1350, 0, 0, 1920, 1020, 0, 0, 1920, 1020)]
    // 125% on 1080p: the width fits, the height is cut to the usable area.
    [InlineData(1906, 1125, 0, 0, 1920, 1032, 7, 0, 1906, 1032)]
    // A second monitor to the right with its taskbar on top.
    [InlineData(1525, 900, 2560, 40, 1920, 1040, 2757, 110, 1525, 900)]
    public void FitWithin_shrinks_to_the_area_and_centres(
        int w, int h, int ax, int ay, int aw, int ah, int x, int y, int fw, int fh)
    {
        var fitted = WindowCapture.FitWithin(new System.Drawing.Size(w, h), new System.Drawing.Rectangle(ax, ay, aw, ah));

        Assert.Equal(new System.Drawing.Rectangle(x, y, fw, fh), fitted);
    }

    [Fact]
    public void PrepareTarget_creates_missing_folders()
    {
        var path = Path.Combine(_dir, "FurMark", "GTX 750", "card.png");

        WindowCapture.PrepareTarget(path);

        Assert.True(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public void Overwriting_an_uppercase_PNG_leaves_a_lowercase_extension()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "card.PNG"), "old");
        var path = Path.Combine(_dir, "card.png");

        WindowCapture.PrepareTarget(path);
        File.WriteAllText(path, "new");

        var file = Assert.Single(Directory.GetFiles(_dir));
        Assert.Equal("card.png", Path.GetFileName(file));
        Assert.Equal("new", File.ReadAllText(file));
    }

    [Fact]
    public void A_window_is_checked_for_cover_at_its_centre_and_near_each_corner()
    {
        var points = WindowCapture.CoverCheckPoints(new System.Drawing.Rectangle(100, 50, 1000, 500));

        Assert.Equal(
            [new(600, 300), new(300, 150), new(900, 150), new(300, 450), new(900, 450)],
            points);
        Assert.All(points, p => Assert.True(new System.Drawing.Rectangle(100, 50, 1000, 500).Contains(p)));
    }

    [Fact]
    public void A_window_with_no_visible_area_has_nothing_to_check() =>
        Assert.Empty(WindowCapture.CoverCheckPoints(System.Drawing.Rectangle.Empty));
}
