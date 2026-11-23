using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Sounds;

namespace GpuBenchRunner.Core.Tests.Sounds;

public class AlertPlayerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(JobOutcome.Passed, false, AlertSound.JobPassed)]
    [InlineData(JobOutcome.Passed, true, AlertSound.JobFailed)]
    [InlineData(JobOutcome.Failed, true, AlertSound.JobFailed)]
    [InlineData(JobOutcome.Aborted, true, AlertSound.WatchdogAbort)]
    [InlineData(JobOutcome.Cancelled, false, null)]
    public void Each_job_end_has_its_sound(JobOutcome outcome, bool failedStep, AlertSound? expected)
    {
        var result = new JobResult(outcome, string.Empty, [])
        {
            Steps = new Dictionary<string, StepResult> { ["gpuz"] = StepResult.Passed, ["occt"] = failedStep ? StepResult.Failed : StepResult.Passed },
        };

        Assert.Equal(expected, AlertPlayer.ForJob(result));
    }

    [Fact]
    public async Task A_finished_job_repeats_every_30_seconds_for_5_minutes()
    {
        var output = new FakeOutput();
        var clock = new FakeClock(output);
        using var player = new AlertPlayer(output, () => new SoundConfig(), clock);

        player.PlayJobEnd(new JobResult(JobOutcome.Passed, string.Empty, []));
        await WaitUntil(() => !player.IsRepeating);

        Assert.Equal(10, output.Plays.Count);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => TimeSpan.FromSeconds(30 * i)), output.Plays.Select(p => p.At));
    }

    [Fact]
    public async Task A_watchdog_abort_repeats_every_10_seconds()
    {
        var output = new FakeOutput();
        var clock = new FakeClock(output);
        using var player = new AlertPlayer(output, () => new SoundConfig { RepeatMinutes = 1 }, clock);

        player.PlayJobEnd(new JobResult(JobOutcome.Aborted, string.Empty, []));
        await WaitUntil(() => !player.IsRepeating);

        Assert.Equal(6, output.Plays.Count);
        Assert.Equal(TimeSpan.FromSeconds(50), output.Plays[^1].At);
    }

    [Fact]
    public async Task Acknowledging_stops_the_repeats()
    {
        var output = new FakeOutput();
        var clock = new FakeClock(output);
        using var player = new AlertPlayer(output, () => new SoundConfig(), clock);
        output.OnPlay = count =>
        {
            if (count == 3)
                Assert.True(player.Acknowledge());
        };

        player.PlayJobEnd(new JobResult(JobOutcome.Failed, string.Empty, []));
        await WaitUntil(() => !player.IsRepeating);

        Assert.Equal(3, output.Plays.Count);
        Assert.False(player.Acknowledge());
    }

    [Fact]
    public void A_cancelled_job_is_silent()
    {
        var output = new FakeOutput();
        using var player = new AlertPlayer(output, () => new SoundConfig(), new FakeClock(output));

        player.PlayJobEnd(new JobResult(JobOutcome.Cancelled, string.Empty, []));

        Assert.False(player.IsRepeating);
        Assert.Empty(output.Plays);
    }

    [Fact]
    public async Task Muted_plays_nothing_but_Test_still_plays()
    {
        var output = new FakeOutput();
        using var player = new AlertPlayer(output, () => new SoundConfig { Muted = true }, new FakeClock(output));

        player.Play(AlertSound.SheetWritten);
        player.PlayJobEnd(new JobResult(JobOutcome.Passed, string.Empty, []));
        await player.TestAsync();

        var test = Assert.Single(output.Plays);
        Assert.Equal(AlertSounds.RenderAll(1.0).Length, test.Samples.Length);
    }

    [Fact]
    public async Task Stopping_the_test_ends_it_early()
    {
        var output = new FakeOutput { Slow = true, SlowFor = TimeSpan.FromSeconds(30) };
        using var player = new AlertPlayer(output, () => new SoundConfig(), new FakeClock(output));
        using var stop = new CancellationTokenSource();

        var test = player.TestAsync(stop.Token);
        await WaitUntil(() => output.Plays.Count == 1);
        stop.Cancel();

        await test.WaitAsync(Wait);
        Assert.True(output.WasStopped);
    }

    [Fact]
    public async Task A_sound_plays_on_the_chosen_device_at_the_chosen_volume()
    {
        var output = new FakeOutput();
        using var player = new AlertPlayer(output, () => new SoundConfig { Volume = 50, OutputDevice = "SAMSUNG" }, new FakeClock(output));

        player.Play(AlertSound.TemperatureWarning);
        await WaitUntil(() => output.Plays.Count == 1);

        var play = output.Plays[0];
        Assert.Equal("SAMSUNG", play.Device);
        Assert.Equal(SoundSynth.Peak * 0.25f, play.Samples.Max(Math.Abs), 4);
    }

    [Fact]
    public async Task Sounds_play_one_at_a_time()
    {
        var output = new FakeOutput { Slow = true };
        using var player = new AlertPlayer(output, () => new SoundConfig(), new FakeClock(output));

        player.Play(AlertSound.TemperatureWarning);
        player.Play(AlertSound.SheetWritten);
        await WaitUntil(() => output.Plays.Count == 2);

        Assert.Equal(1, output.MostAtOnce);
    }

    [Fact]
    public async Task A_playback_problem_is_reported_not_thrown()
    {
        var output = new FakeOutput { Fails = true };
        using var player = new AlertPlayer(output, () => new SoundConfig(), new FakeClock(output));
        var problem = new TaskCompletionSource<string>();
        player.Problem += message => problem.TrySetResult(message);

        player.Play(AlertSound.SheetWritten);

        Assert.Equal("no device", await problem.Task.WaitAsync(Wait));
    }

    [Theory]
    [InlineData(100, 1f)]
    [InlineData(50, 0.25f)]
    [InlineData(0, 0f)]
    [InlineData(150, 1f)]
    public void The_volume_follows_loudness(int volume, float gain) =>
        Assert.Equal(0.5f * gain, AlertPlayer.Scaled([0.5f], volume)[0], 5);

    private static async Task WaitUntil(Func<bool> condition)
    {
        var until = DateTime.UtcNow + Wait;
        while (!condition())
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException();
            await Task.Delay(10);
        }
    }

    private sealed record Play(TimeSpan At, string Device, float[] Samples);

    /// <summary>Plays instantly (or after a short real wait when slow), recording each play at the fake clock's time.</summary>
    private sealed class FakeOutput : ISoundOutput
    {
        private readonly object _gate = new();
        private int _playing;

        public List<Play> Plays { get; } = [];

        public TimeSpan Now { get; set; }

        public bool Slow { get; init; }

        public TimeSpan SlowFor { get; init; } = TimeSpan.FromMilliseconds(50);

        public bool WasStopped { get; private set; }

        public bool Fails { get; init; }

        public int MostAtOnce { get; private set; }

        public Action<int>? OnPlay { get; set; }

        public async Task PlayAsync(float[] samples, string device, CancellationToken cancellationToken)
        {
            if (Fails)
                throw new InvalidOperationException("no device");

            int count;
            lock (_gate)
            {
                MostAtOnce = Math.Max(MostAtOnce, ++_playing);
                Plays.Add(new Play(Now, device, samples));
                count = Plays.Count;
            }

            try
            {
                if (Slow)
                    await Task.Delay(SlowFor, cancellationToken);
                OnPlay?.Invoke(count);
            }
            catch (OperationCanceledException)
            {
                WasStopped = true;
                throw;
            }
            finally
            {
                lock (_gate)
                    _playing--;
            }
        }
    }

    /// <summary>A clock whose delays pass at once, moving the time on.</summary>
    private sealed class FakeClock(FakeOutput output) : IAlertClock
    {
        private static readonly DateTimeOffset Start = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

        public DateTimeOffset Now => Start + output.Now;

        public Task Delay(TimeSpan delay, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            output.Now += delay;
            return Task.CompletedTask;
        }
    }
}
