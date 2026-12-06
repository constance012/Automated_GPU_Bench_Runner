using System.Drawing;
using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.Tests.Capture;

public class PixelReaderTests
{
    [Fact]
    public void Every_pixel_reads_as_the_bitmap_has_it()
    {
        using var frame = new Bitmap(37, 23); // odd sizes: rows padded in memory
        for (var y = 0; y < frame.Height; y++)
        for (var x = 0; x < frame.Width; x++)
            frame.SetPixel(x, y, Color.FromArgb(255, x * 6, y * 11, (x + y) % 256));

        var pixels = PixelReader.Of(frame);

        Assert.Equal((37, 23), (pixels.Width, pixels.Height));
        for (var y = 0; y < frame.Height; y++)
        for (var x = 0; x < frame.Width; x++)
            Assert.Equal(frame.GetPixel(x, y).ToArgb(), pixels.GetPixel(x, y).ToArgb());
    }

    [Fact]
    public void A_frame_is_read_once_and_shared()
    {
        using var frame = new Bitmap(4, 4);
        Assert.Same(PixelReader.Of(frame), PixelReader.Of(frame));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(4, 0)]
    [InlineData(0, 4)]
    public void Outside_the_frame_throws(int x, int y)
    {
        using var frame = new Bitmap(4, 4);
        Assert.Throws<ArgumentOutOfRangeException>(() => PixelReader.Of(frame).GetPixel(x, y));
    }
}
