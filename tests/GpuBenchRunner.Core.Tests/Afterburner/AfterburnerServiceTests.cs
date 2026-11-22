using GpuBenchRunner.Core.Afterburner;
using static GpuBenchRunner.Core.Tests.Afterburner.AfterburnerConfigFileTests;

namespace GpuBenchRunner.Core.Tests.Afterburner;

public sealed class AfterburnerServiceTests : IDisposable
{
    private static readonly AfterburnerGpu[] Gtx1080Ti = [new("GTX 1080 Ti", "GDDR5X")];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));
    private readonly string _exe;
    private readonly string _cfg;
    private readonly string _backupDir;

    public AfterburnerServiceTests()
    {
        _exe = Path.Combine(_dir, "MSI Afterburner", "MSIAfterburner.exe");
        _cfg = AfterburnerService.ConfigPathFor(_exe);
        _backupDir = Path.Combine(_dir, "data");
        Directory.CreateDirectory(Path.GetDirectoryName(_cfg)!);
        File.WriteAllText(_exe, string.Empty);
        File.Copy(FixturePath("single_gpu.cfg"), _cfg);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private AfterburnerService Service(FakeAfterburner process, string? configured = null) =>
        new(configured ?? _exe, _backupDir, process, () => Path.Combine(_dir, "missing", "MSIAfterburner.exe"));

    [Fact]
    public async Task A_running_Afterburner_is_closed_relabelled_and_started_again()
    {
        var process = new FakeAfterburner { IsRunning = true };

        var result = await Service(process).LabelAsync(Gtx1080Ti);

        Assert.Equal(AfterburnerOutcome.Labelled, result.Outcome);
        Assert.Equal(["close", "start " + _exe], process.Calls);
        Assert.Equal("GDDR5X", AfterburnerConfigFile.Load(_cfg).GroupOf("Memory clock"));
        Assert.Equal(Fixture("single_gpu.cfg"), File.ReadAllText(Path.Combine(_backupDir, AfterburnerService.BackupFileName), AfterburnerConfigFile.FileEncoding));
        Assert.Equal(["GPU voltage"], result.Skipped);
    }

    [Fact]
    public async Task Nothing_to_change_leaves_a_running_Afterburner_alone()
    {
        await Service(new FakeAfterburner()).LabelAsync(Gtx1080Ti);
        var before = File.ReadAllText(_cfg);
        var process = new FakeAfterburner { IsRunning = true };

        var result = await Service(process).LabelAsync(Gtx1080Ti);

        Assert.Equal(AfterburnerOutcome.UpToDate, result.Outcome);
        Assert.Empty(process.Calls);
        Assert.Equal(before, File.ReadAllText(_cfg));
    }

    [Fact]
    public async Task An_Afterburner_that_is_not_running_is_started_after_the_edit()
    {
        var process = new FakeAfterburner();

        var result = await Service(process).LabelAsync(Gtx1080Ti);

        Assert.Equal(AfterburnerOutcome.Labelled, result.Outcome);
        Assert.Equal(["start " + _exe], process.Calls);
    }

    [Fact]
    public async Task An_Afterburner_that_will_not_exit_is_left_as_it_is()
    {
        var before = File.ReadAllText(_cfg);
        var process = new FakeAfterburner { IsRunning = true, Closes = false };

        var result = await Service(process).LabelAsync(Gtx1080Ti);

        Assert.Equal(AfterburnerOutcome.NotClosed, result.Outcome);
        Assert.Equal(["close"], process.Calls);
        Assert.Equal(before, File.ReadAllText(_cfg));
        Assert.False(File.Exists(Path.Combine(_backupDir, AfterburnerService.BackupFileName)));
    }

    [Fact]
    public async Task Settings_Afterburner_saves_as_it_exits_are_kept()
    {
        var process = new FakeAfterburner
        {
            IsRunning = true,
            OnClose = () => File.WriteAllText(_cfg,
                File.ReadAllText(_cfg, AfterburnerConfigFile.FileEncoding).Replace("Group=16Gb-3200", "Group=16Gb-2133"),
                AfterburnerConfigFile.FileEncoding),
        };

        await Service(process).LabelAsync(Gtx1080Ti);

        var file = AfterburnerConfigFile.Load(_cfg);
        Assert.Equal("16Gb-2133", file.GroupOf("RAM usage"));
        Assert.Equal("GDDR5X", file.GroupOf("Memory usage"));
    }

    [Fact]
    public async Task A_list_without_the_GPUs_graphs_neither_closes_nor_writes()
    {
        File.WriteAllText(_cfg, "[Settings]\r\nSources=+CPU temperature,+Framerate\r\n", AfterburnerConfigFile.FileEncoding);
        var process = new FakeAfterburner { IsRunning = true };

        var result = await Service(process).LabelAsync([new("GTX 690", "GDDR5"), new("GTX 690", "GDDR5")]);

        Assert.Equal(AfterburnerOutcome.Mismatch, result.Outcome);
        Assert.True(result.IsProblem);
        Assert.Empty(process.Calls);
    }

    [Fact]
    public async Task A_list_named_for_another_GPU_count_is_relabelled_and_reports_the_added_graphs()
    {
        var process = new FakeAfterburner { IsRunning = true };

        var result = await Service(process).LabelAsync([new("GTX 690", "GDDR5"), new("GTX 690", "GDDR5")]);

        Assert.Equal(AfterburnerOutcome.Labelled, result.Outcome);
        Assert.Equal(14, result.Added!.Count);
        Assert.Equal("GTX 690 2", AfterburnerConfigFile.Load(_cfg).GroupOf("GPU2 power"));
    }

    [Fact]
    public async Task The_running_Afterburner_is_found_when_no_path_is_set()
    {
        var process = new FakeAfterburner { IsRunning = true, ExePath = _exe };

        var result = await Service(process, configured: string.Empty).LabelAsync(Gtx1080Ti);

        Assert.Equal(_exe, result.ExePath);
        Assert.Equal(AfterburnerOutcome.Labelled, result.Outcome);
    }

    [Fact]
    public async Task No_Afterburner_anywhere_is_reported()
    {
        var result = await Service(new FakeAfterburner(), configured: Path.Combine(_dir, "nope.exe")).LabelAsync(Gtx1080Ti);

        Assert.Equal(AfterburnerOutcome.NotFound, result.Outcome);
    }

    private sealed class FakeAfterburner : IAfterburnerProcess
    {
        public bool IsRunning { get; set; }

        public string? ExePath { get; init; }

        public bool Closes { get; init; } = true;

        public Action? OnClose { get; init; }

        public List<string> Calls { get; } = [];

        public string? RunningExePath() => IsRunning ? ExePath : null;

        public Task<bool> CloseAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Calls.Add("close");
            if (!Closes)
                return Task.FromResult(false);
            OnClose?.Invoke();
            IsRunning = false;
            return Task.FromResult(true);
        }

        public void Start(string exePath)
        {
            Calls.Add("start " + exePath);
            IsRunning = true;
        }
    }
}
