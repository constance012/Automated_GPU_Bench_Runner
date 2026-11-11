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
