using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GpuBenchRunner.Core.Capture;

/// <summary>
/// A screenshot's pixels read once: <see cref="Bitmap.GetPixel"/> locks the whole bitmap for every pixel, which made
/// the pixel checks (Heaven's dialog, FurMark's panel, OCCT's buttons) read thousands of pixels the slow way. The copy is
/// made on a frame's first read and shared by every check on the same frame, so a frame must not be drawn on after it
/// has been read.
/// </summary>
public sealed class PixelReader
{
    private static readonly ConditionalWeakTable<Bitmap, PixelReader> Cache = new();

    private readonly int[] _argb;

    private PixelReader(int width, int height, int[] argb)
    {
        Width = width;
        Height = height;
        _argb = argb;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The frame's pixels, read on the first call for this bitmap.</summary>
    public static PixelReader Of(Bitmap frame) => Cache.GetValue(frame, Read);

    public Color GetPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            throw new ArgumentOutOfRangeException(x < 0 || x >= Width ? nameof(x) : nameof(y));
        return Color.FromArgb(_argb[y * Width + x]);
    }

    private static PixelReader Read(Bitmap frame)
    {
        var width = frame.Width;
        var height = frame.Height;
        var argb = new int[width * height];
        var data = frame.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, argb, y * width, width);
        }
        finally
        {
            frame.UnlockBits(data);
        }

        return new PixelReader(width, height, argb);
    }
}
