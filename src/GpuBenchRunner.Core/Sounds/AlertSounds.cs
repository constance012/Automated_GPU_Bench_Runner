namespace GpuBenchRunner.Core.Sounds;

/// <summary>The events that make a sound.</summary>
public enum AlertSound
{
    /// <summary>The job finished and every step passed.</summary>
    JobPassed,

    /// <summary>The job finished with a failed step, or a crash or error stopped it.</summary>
    JobFailed,

    /// <summary>A GPU went above the warning temperature (85 °C).</summary>
    TemperatureWarning,

    /// <summary>The watchdog aborted the job (above 95 °C).</summary>
    WatchdogAbort,

    /// <summary>The results were written to the inventory sheet.</summary>
    SheetWritten,

    /// <summary>The Game step's game has opened: time for the operator to run its benchmark.</summary>
    GameReady,
}

/// <summary>
/// The alert sounds, made from notes. The main notes sit around 0.6–3 kHz, where hearing is most sensitive and small
/// speakers are loudest; low notes get their audible part from strong harmonics. Each sound has its own rhythm and
/// direction (rising, falling, two beeps, siren), so it can be told apart half-heard, and every one is normalized
/// to the same peak (<see cref="SoundSynth.Peak"/>).
/// </summary>
public static class AlertSounds
{
    /// <summary>A bright bell: the fundamental and a little of the next harmonics.</summary>
    private static readonly double[] Chime = [1, 0.35, 0.15, 0.06];

    /// <summary>Odd harmonics only, like a square wave: a buzz that carries.</summary>
    private static readonly double[] Buzz = [1, 0, 0.45, 0, 0.3, 0, 0.2, 0, 0.12];

    private static readonly double[] Beep = [1, 0.25, 0.12];

    /// <summary>Almost a pure tone, for the quiet confirmation.</summary>
    private static readonly double[] Soft = [1, 0.12];

    public static IReadOnlyList<AlertSound> All { get; } = Enum.GetValues<AlertSound>();

    public static float[] Render(AlertSound sound) => SoundSynth.Render(Notes(sound));

    /// <summary>The notes of each sound; a change here is a change to how it sounds.</summary>
    public static IReadOnlyList<Note> Notes(AlertSound sound) => sound switch
    {
        // C6, E6, G6 a sixth of a second apart, ringing on: a rising "done" chime.
        AlertSound.JobPassed =>
        [
            new(0.00, 0.90, 1046.5, 1046.5, Chime, Decay: 4),
            new(0.16, 0.90, 1318.5, 1318.5, Chime, Decay: 4),
            new(0.32, 1.30, 1568.0, 1568.0, Chime, Decay: 3),
        ],

        // Two buzzing notes, each sliding down, the second lower: "uh-oh". The lowest of the sounds, but still high
        // enough to carry across a room.
        AlertSound.JobFailed =>
        [
            new(0.00, 0.38, 1050, 880, Buzz),
            new(0.50, 0.60, 830, 620, Buzz),
        ],

        // Two short 2 kHz beeps.
        AlertSound.TemperatureWarning =>
        [
            new(0.00, 0.12, 2000, 2000, Beep),
            new(0.22, 0.12, 2000, 2000, Beep),
        ],

        // Eight high/low pairs, 2.4 kHz and 1.6 kHz, 0.15 s each: an urgent siren.
        AlertSound.WatchdogAbort => Enumerable.Range(0, 16)
            .Select(i => new Note(i * 0.15, 0.15, i % 2 == 0 ? 2400 : 1600, i % 2 == 0 ? 2400 : 1600, Beep))
            .ToList(),

        // One soft A6 bell.
        AlertSound.SheetWritten => [new(0.00, 0.80, 1760, 1760, Soft, Decay: 5)],

        // G5 then D6, a fifth up, twice: a "your turn" call, unlike the three-note "done" chime.
        AlertSound.GameReady =>
        [
            new(0.00, 0.30, 784.0, 784.0, Chime, Decay: 6),
            new(0.18, 0.45, 1174.7, 1174.7, Chime, Decay: 5),
            new(0.75, 0.30, 784.0, 784.0, Chime, Decay: 6),
            new(0.93, 0.70, 1174.7, 1174.7, Chime, Decay: 4),
        ],

        _ => throw new ArgumentOutOfRangeException(nameof(sound), sound, null),
    };

    /// <summary>Every sound in turn with <paramref name="gapSeconds"/> of silence between, as the Test button plays them.</summary>
    public static float[] RenderAll(double gapSeconds)
    {
        var gap = new float[(int)Math.Round(gapSeconds * SoundSynth.SampleRate)];
        var all = new List<float>();
        foreach (var sound in All)
        {
            if (all.Count > 0)
                all.AddRange(gap);
            all.AddRange(Render(sound));
        }

        return [.. all];
    }
}
