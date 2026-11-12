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
}
