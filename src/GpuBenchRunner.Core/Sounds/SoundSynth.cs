namespace GpuBenchRunner.Core.Sounds;

/// <summary>
/// One note of a sound: a tone that starts at <paramref name="Start"/> seconds and lasts <paramref name="Seconds"/>,
/// gliding in a straight line from <paramref name="Frequency"/> to <paramref name="EndFrequency"/> Hz.
/// <paramref name="Harmonics"/> holds the level of each harmonic, the fundamental first ([1, 0.3] = the tone plus its
/// octave at 30 %). <paramref name="Decay"/> fades it like a bell (level e^(-Decay·t)); 0 holds it steady.
/// </summary>
public sealed record Note(double Start, double Seconds, double Frequency, double EndFrequency, double[] Harmonics, double Decay = 0, double Gain = 1)
{
    public double End => Start + Seconds;
}

/// <summary>
/// Turns notes into mono samples (-1..1) at <see cref="SampleRate"/>: each note's harmonics summed with a running
/// phase (so glides have no clicks), a short fade in and out, then the whole sound scaled to <see cref="Peak"/>.
/// </summary>
public static class SoundSynth
{
    public const int SampleRate = 44_100;

    /// <summary>Every sound's loudest sample: about -1 dBFS, just below full scale.</summary>
    public const float Peak = 0.89f;

    private const double AttackSeconds = 0.004;
    private const double ReleaseSeconds = 0.012;

    public static float[] Render(IReadOnlyList<Note> notes)
    {
        if (notes.Count == 0)
            return [];

        var samples = new float[(int)Math.Ceiling(notes.Max(n => n.End) * SampleRate)];
        foreach (var note in notes)
            Add(samples, note);
        Normalize(samples, Peak);
        return samples;
    }

    /// <summary>Scales the samples so the loudest one is <paramref name="peak"/>; silence stays silent.</summary>
    public static void Normalize(float[] samples, float peak)
    {
        var max = 0f;
        foreach (var s in samples)
            max = Math.Max(max, Math.Abs(s));
        if (max == 0)
            return;

        var scale = peak / max;
        for (var i = 0; i < samples.Length; i++)
            samples[i] *= scale;
    }

    private static void Add(float[] samples, Note note)
    {
        var first = (int)Math.Round(note.Start * SampleRate);
        var count = (int)Math.Round(note.Seconds * SampleRate);
        var phase = 0.0;
        for (var i = 0; i < count && first + i < samples.Length; i++)
        {
            var t = (double)i / SampleRate;
            var frequency = note.Frequency + (note.EndFrequency - note.Frequency) * (t / note.Seconds);
            var value = 0.0;
            for (var h = 0; h < note.Harmonics.Length; h++)
                value += note.Harmonics[h] * Math.Sin((h + 1) * phase);

            samples[first + i] += (float)(value * Envelope(note, t) * note.Gain);
            phase += 2 * Math.PI * frequency / SampleRate;
        }
    }

    private static double Envelope(Note note, double t)
    {
        var level = note.Decay > 0 ? Math.Exp(-note.Decay * t) : 1;
        if (t < AttackSeconds)
            level *= t / AttackSeconds;
        var left = note.Seconds - t;
        if (left < ReleaseSeconds)
            level *= Math.Max(0, left / ReleaseSeconds);
        return level;
    }
}
