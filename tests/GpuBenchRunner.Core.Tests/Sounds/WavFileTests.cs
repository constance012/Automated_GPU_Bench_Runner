using System.Text;
using GpuBenchRunner.Core.Sounds;

namespace GpuBenchRunner.Core.Tests.Sounds;

public class WavFileTests
{
    [Fact]
    public void The_header_describes_16_bit_mono_PCM()
    {
        var bytes = WavFile.ToBytes([0f, 0.5f, -1f]);

        Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal(bytes.Length - 8, BitConverter.ToInt32(bytes, 4));
        Assert.Equal("WAVEfmt ", Encoding.ASCII.GetString(bytes, 8, 8));
        Assert.Equal(1, BitConverter.ToInt16(bytes, 20));
        Assert.Equal(1, BitConverter.ToInt16(bytes, 22));
        Assert.Equal(SoundSynth.SampleRate, BitConverter.ToInt32(bytes, 24));
        Assert.Equal(SoundSynth.SampleRate * 2, BitConverter.ToInt32(bytes, 28));
        Assert.Equal(16, BitConverter.ToInt16(bytes, 34));
        Assert.Equal("data", Encoding.ASCII.GetString(bytes, 36, 4));
        Assert.Equal(6, BitConverter.ToInt32(bytes, 40));
        Assert.Equal(44 + 6, bytes.Length);
    }

    [Fact]
    public void Samples_are_scaled_to_16_bits_and_clamped()
    {
        var bytes = WavFile.ToBytes([0f, 0.5f, -1f, 2f]);

        Assert.Equal(0, BitConverter.ToInt16(bytes, 44));
        Assert.Equal(16384, BitConverter.ToInt16(bytes, 46));
        Assert.Equal(-short.MaxValue, BitConverter.ToInt16(bytes, 48));
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(bytes, 50));
    }
}
