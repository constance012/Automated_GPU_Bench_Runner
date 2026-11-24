using System.Text;

namespace GpuBenchRunner.Core.Sounds;

/// <summary>Writes mono samples (-1..1) as a 16-bit PCM WAV, the format every Windows player and API takes.</summary>
public static class WavFile
{
    private const short BitsPerSample = 16;
    private const short Channels = 1;

    public static byte[] ToBytes(IReadOnlyList<float> samples, int sampleRate = SoundSynth.SampleRate)
    {
        using var stream = new MemoryStream();
        Write(stream, samples, sampleRate);
        return stream.ToArray();
    }

    public static void Save(string path, IReadOnlyList<float> samples, int sampleRate = SoundSynth.SampleRate) =>
        File.WriteAllBytes(path, ToBytes(samples, sampleRate));

    public static void Write(Stream stream, IReadOnlyList<float> samples, int sampleRate = SoundSynth.SampleRate)
    {
        const int blockAlign = Channels * BitsPerSample / 8;
        var dataBytes = samples.Count * blockAlign;
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataBytes);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write(Channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * blockAlign);
        writer.Write((short)blockAlign);
        writer.Write(BitsPerSample);
        writer.Write("data"u8);
        writer.Write(dataBytes);
        foreach (var sample in samples)
            writer.Write((short)Math.Round(Math.Clamp(sample, -1f, 1f) * short.MaxValue));
    }
}
