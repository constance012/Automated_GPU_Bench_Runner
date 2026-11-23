using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.Core.Sounds;

/// <summary>Plays samples on a playback device. The app plugs in WASAPI; tests use a fake.</summary>
public interface ISoundOutput
{
    /// <summary>
    /// Plays mono samples at <see cref="SoundSynth.SampleRate"/> and returns when they have played (or
    /// <paramref name="cancellationToken"/> stops them). <paramref name="device"/> is a name without its driver part
    /// (<see cref="AudioDeviceNames"/>); empty, or a device that isn't there, plays on Windows' default.
    /// </summary>
    Task PlayAsync(float[] samples, string device, CancellationToken cancellationToken);
}

/// <summary>The clock the repeats run on; tests use one that moves on at once.</summary>
public interface IAlertClock
{
    DateTimeOffset Now { get; }

    Task Delay(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed class SystemAlertClock : IAlertClock
{
    public static readonly SystemAlertClock Instance = new();

    public DateTimeOffset Now => DateTimeOffset.UtcNow;

    public Task Delay(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
}

/// <summary>
/// Plays the alert sounds, one at a time: a sound asked for while another plays waits for it. The sounds are made once,
/// in the background, when the player is created. A repeating sound (the end of a job, a watchdog abort) plays again
/// every interval until <see cref="Acknowledge"/> (a click or key on the form), a new repeat, or
/// <see cref="SoundConfig.RepeatMinutes"/>. Muted plays nothing. Playback problems go to <see cref="Problem"/>, never
/// further: a sound never fails a job.
/// </summary>
public sealed class AlertPlayer : IDisposable
{
    private readonly ISoundOutput _output;
    private readonly Func<SoundConfig> _config;
    private readonly IAlertClock _clock;
    private readonly Task<Dictionary<AlertSound, float[]>> _sounds;
    private readonly SemaphoreSlim _playing = new(1, 1);
    private readonly CancellationTokenSource _disposed = new();
    private readonly object _gate = new();
    private CancellationTokenSource? _repeat;

    public AlertPlayer(ISoundOutput output, Func<SoundConfig> config, IAlertClock? clock = null)
    {
        _output = output;
        _config = config;
        _clock = clock ?? SystemAlertClock.Instance;
        _sounds = Task.Run(() => AlertSounds.All.ToDictionary(s => s, AlertSounds.Render));
    }

    /// <summary>Raised (on a pool thread) when a sound could not be played, with the reason.</summary>
    public event Action<string>? Problem;

    /// <summary>True while a sound repeats, waiting for the operator.</summary>
    public bool IsRepeating
    {
        get
        {
            lock (_gate)
                return _repeat is not null;
        }
    }

    /// <summary>
    /// The sound for a finished job: <see cref="AlertSound.JobPassed"/> when every step passed,
    /// <see cref="AlertSound.JobFailed"/> when a step failed (OCCT VRAM errors too) or a crash or error stopped it,
    /// <see cref="AlertSound.WatchdogAbort"/> for an overheat abort, and none for a Cancel (the operator is there).
    /// </summary>
    public static AlertSound? ForJob(JobResult result) => result.Outcome switch
    {
        JobOutcome.Passed when result.Steps.Values.Any(r => r == StepResult.Failed) => AlertSound.JobFailed,
        JobOutcome.Passed => AlertSound.JobPassed,
        JobOutcome.Failed => AlertSound.JobFailed,
        JobOutcome.Aborted => AlertSound.WatchdogAbort,
        _ => null,
    };

    /// <summary>Plays the job's sound (<see cref="ForJob"/>) until acknowledged; nothing for a Cancel.</summary>
    public void PlayJobEnd(JobResult result)
    {
        if (ForJob(result) is not { } sound)
            return;
        var config = _config();
        var seconds = sound == AlertSound.WatchdogAbort ? config.AbortRepeatSeconds : config.JobEndRepeatSeconds;
        PlayUntilAcknowledged(sound, TimeSpan.FromSeconds(seconds), TimeSpan.FromMinutes(config.RepeatMinutes));
    }

    /// <summary>Plays a sound once, after any sound already playing.</summary>
    public void Play(AlertSound sound)
    {
        if (_config().Muted)
            return;
        _ = PlayOnceAsync(() => _sounds.Result[sound], _disposed.Token);
    }

    /// <summary>
    /// Plays a sound now and again every <paramref name="interval"/> (counted from the start of each play) until
    /// <see cref="Acknowledge"/>, or until <paramref name="maxDuration"/> has passed since the first. Replaces a sound
    /// already repeating.
    /// </summary>
    public void PlayUntilAcknowledged(AlertSound sound, TimeSpan interval, TimeSpan maxDuration)
    {
        Acknowledge();
        if (_config().Muted)
            return;

        var repeat = CancellationTokenSource.CreateLinkedTokenSource(_disposed.Token);
        lock (_gate)
            _repeat = repeat;
        _ = RepeatAsync(sound, interval < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : interval, maxDuration, repeat);
    }

    /// <summary>Stops a repeating sound, the play in progress included. False when nothing was repeating.</summary>
    public bool Acknowledge()
    {
        CancellationTokenSource? repeat;
        lock (_gate)
        {
            repeat = _repeat;
            _repeat = null;
        }

        if (repeat is null)
            return false;
        try
        {
            repeat.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // It had just stopped by itself.
        }

        return true;
    }

    /// <summary>
    /// Every sound in turn with a second between them, muted or not (the Sound row's Test button). Returns when they
    /// have played, or at once when <paramref name="cancellationToken"/> stops them (the Stop button).
    /// </summary>
    public async Task TestAsync(CancellationToken cancellationToken = default)
    {
        using var test = CancellationTokenSource.CreateLinkedTokenSource(_disposed.Token, cancellationToken);
        await PlayOnceAsync(() => AlertSounds.RenderAll(1.0), test.Token).ConfigureAwait(false);
    }

    private async Task RepeatAsync(AlertSound sound, TimeSpan interval, TimeSpan maxDuration, CancellationTokenSource repeat)
    {
        var token = repeat.Token;
        try
        {
            var first = _clock.Now;
            while (!token.IsCancellationRequested)
            {
                var start = _clock.Now;
                await PlayOnceAsync(() => _sounds.Result[sound], token).ConfigureAwait(false);
                var next = start + interval;
                if (next - first >= maxDuration)
                    break;
                var wait = next - _clock.Now;
                if (wait > TimeSpan.Zero)
                    await _clock.Delay(wait, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Acknowledged, replaced or closing.
        }
        finally
        {
            lock (_gate)
            {
                if (_repeat == repeat)
                    _repeat = null;
            }

            repeat.Dispose();
        }
    }

    private async Task PlayOnceAsync(Func<float[]> samples, CancellationToken cancellationToken)
    {
        try
        {
            await _sounds.ConfigureAwait(false);
            await _playing.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            var config = _config();
            await _output.PlayAsync(Scaled(samples(), config.Volume), config.OutputDevice, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (Exception ex)
        {
            Problem?.Invoke(ex.Message);
        }
        finally
        {
            _playing.Release();
        }
    }

    /// <summary>
    /// A copy scaled by the volume (0–100). The slider follows loudness, not amplitude: amplitude is (volume/100)²,
    /// so 50 is about a quarter of the amplitude (-12 dB) and the low end is fine-grained.
    /// </summary>
    public static float[] Scaled(float[] samples, int volume)
    {
        var gain = (float)Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 2);
        var scaled = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++)
            scaled[i] = samples[i] * gain;
        return scaled;
    }

    /// <summary>Stops every sound; nothing plays afterwards.</summary>
    public void Dispose() => _disposed.Cancel();
}
