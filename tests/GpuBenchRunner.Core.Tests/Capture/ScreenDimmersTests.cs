using System.Drawing;
using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.Tests.Capture;

public class ScreenDimmersTests
{
    private const int Layered = 0x0008_0000;
    private const int Transparent = 0x0020;
    private const int Topmost = 0x0008;

    // Dimmer 2.0.1's windows on the 1440p PC: extended style 0x80028, one per monitor.
    private const int DimmerStyle = 0x80028;

    private static readonly Rectangle Monitor = new(0, 0, 2560, 1440);

    [Fact]
    public void Dimmers_click_through_overlay_over_its_monitor_counts()
    {
        Assert.True(ScreenDimmers.IsDimmingOverlay(DimmerStyle, Monitor, Monitor));
        Assert.True(ScreenDimmers.IsDimmingOverlay(DimmerStyle, new Rectangle(-1920, 185, 1920, 1080), new Rectangle(-1920, 185, 1920, 1080)));
    }

    [Theory]
    [InlineData(Layered | Transparent)] // not above everything
    [InlineData(Layered | Topmost)] // takes clicks: a real window, e.g. a full-screen topmost app
    [InlineData(Transparent | Topmost)] // not see-through
    [InlineData(0)]
    public void Other_full_screen_windows_do_not(int style) =>
        Assert.False(ScreenDimmers.IsDimmingOverlay(style, Monitor, Monitor));

    [Fact]
    public void A_small_overlay_is_not_a_dimmer() =>
        Assert.False(ScreenDimmers.IsDimmingOverlay(DimmerStyle, new Rectangle(100, 100, 800, 600), Monitor));

    [Fact]
    public void Nothing_to_pause_restores_nothing()
    {
        using var pause = new DimmerPause([]);
        Assert.Empty(pause.Programs);
        pause.Dispose(); // twice is fine
    }
}
