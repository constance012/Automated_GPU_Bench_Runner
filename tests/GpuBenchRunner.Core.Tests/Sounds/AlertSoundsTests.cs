using GpuBenchRunner.Core.Sounds;

namespace GpuBenchRunner.Core.Tests.Sounds;

public class AlertSoundsTests
{
    public static TheoryData<AlertSound> Sounds() => [.. AlertSounds.All];

    [Theory]
    [MemberData(nameof(Sounds))]
    public void Every_sound_peaks_just_below_full_scale(AlertSound sound)
    {
        var samples = AlertSounds.Render(sound);

        Assert.Equal(SoundSynth.Peak, samples.Max(Math.Abs), 4);
    }

    [Theory]
    [MemberData(nameof(Sounds))]
    public void Every_sound_starts_and_ends_silent_so_it_never_clicks(AlertSound sound)
    {
        var samples = AlertSounds.Render(sound);

        Assert.Equal(0, samples[0], 3);
        Assert.True(Math.Abs(samples[^1]) < 0.01, $"last sample {samples[^1]}");
    }

    [Theory]
    [MemberData(nameof(Sounds))]
    public void Every_sound_is_short(AlertSound sound)
    {
        var seconds = (double)AlertSounds.Render(sound).Length / SoundSynth.SampleRate;

        Assert.InRange(seconds, 0.3, 2.5);
    }

    [Theory]
    [MemberData(nameof(Sounds))]
    public void Most_of_every_sound_is_where_hearing_is_sharpest(AlertSound sound)
    {
        var samples = AlertSounds.Render(sound);

        var band = Energy(samples, 600, 4000);
        var total = Energy(samples, 100, 8000);
        Assert.True(band / total > 0.5, $"{band / total:P0} between 0.6 and 4 kHz");
    }

    [Fact]
    public void The_temperature_warning_is_two_beeps_at_2_kHz()
    {
        var samples = AlertSounds.Render(AlertSound.TemperatureWarning);

        Assert.True(Power(samples, 2000) > 100 * Power(samples, 1000));
        Assert.Equal(2, Bursts(samples));
    }

    [Fact]
    public void The_passed_chime_rises_and_the_failure_buzz_falls()
    {
        Assert.True(MainFrequency(AlertSounds.Render(AlertSound.JobPassed), late: true) >
                    MainFrequency(AlertSounds.Render(AlertSound.JobPassed), late: false));
        Assert.True(MainFrequency(AlertSounds.Render(AlertSound.JobFailed), late: true) <
                    MainFrequency(AlertSounds.Render(AlertSound.JobFailed), late: false));
    }

    [Fact]
    public void The_siren_alternates_high_and_low()
    {
        var samples = AlertSounds.Render(AlertSound.WatchdogAbort);
        var step = (int)(0.15 * SoundSynth.SampleRate);

        for (var i = 0; i < 6; i++)
        {
            var part = samples.AsSpan(i * step + step / 4, step / 2).ToArray();
            var (high, low) = (Power(part, 2400), Power(part, 1600));
            Assert.True(i % 2 == 0 ? high > 10 * low : low > 10 * high, $"part {i}");
        }
    }

    [Fact]
    public void All_sounds_in_turn_are_separated_by_the_gap()
    {
        var all = AlertSounds.RenderAll(1.0);

        var expected = AlertSounds.All.Sum(s => AlertSounds.Render(s).Length) +
                       (AlertSounds.All.Count - 1) * SoundSynth.SampleRate;
        Assert.Equal(expected, all.Length);
    }

    [Fact]
    public void Silence_is_left_silent_by_normalizing()
    {
        var samples = new float[10];

        SoundSynth.Normalize(samples, SoundSynth.Peak);

        Assert.All(samples, s => Assert.Equal(0, s));
    }

    /// <summary>The frequency (100 Hz steps, 400–4000 Hz) with the most power in the first or last fifth of the sound.</summary>
    private static int MainFrequency(float[] samples, bool late)
    {
        var length = samples.Length / 5;
        var part = samples.AsSpan(late ? samples.Length - 2 * length : length / 4, length).ToArray();
        return Enumerable.Range(4, 37).Select(f => f * 100).MaxBy(f => Power(part, f));
    }

    /// <summary>How many separate stretches of sound there are (gaps of 20 ms or more split them).</summary>
    private static int Bursts(float[] samples)
    {
        var gap = SoundSynth.SampleRate / 50;
        var (bursts, quiet) = (0, gap);
        foreach (var s in samples)
        {
            if (Math.Abs(s) > 0.01)
            {
                if (quiet >= gap)
                    bursts++;
                quiet = 0;
            }
            else
            {
                quiet++;
            }
        }

        return bursts;
    }

    private static double Energy(float[] samples, int from, int to)
    {
        var sum = 0.0;
        for (var f = from; f <= to; f += 10)
            sum += Power(samples, f);
        return sum;
    }

    /// <summary>The Goertzel power of one frequency.</summary>
    private static double Power(float[] samples, double frequency)
    {
        var coefficient = 2 * Math.Cos(2 * Math.PI * frequency / SoundSynth.SampleRate);
        double s1 = 0, s2 = 0;
        foreach (var x in samples)
        {
            var s0 = x + coefficient * s1 - s2;
            s2 = s1;
            s1 = s0;
        }

        return s1 * s1 + s2 * s2 - coefficient * s1 * s2;
    }
}
