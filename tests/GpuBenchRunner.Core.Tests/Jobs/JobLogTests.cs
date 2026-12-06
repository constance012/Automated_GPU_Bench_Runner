using System.Drawing;
using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Naming;
using GpuBenchRunner.Core.Steps;

namespace GpuBenchRunner.Core.Tests.Jobs;

public sealed class JobLogTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 6, 14, 5, 33);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    private string Logs => Path.Combine(_root, "logs");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_job_gets_a_folder_named_after_its_start_and_card_with_its_lines()
    {
        using (var log = JobLog.Start(Logs, Start, "GPU-0123 Galax GTX 750: Slim/OC"))
        {
            log.Write(new ConsoleEvent(Start, ConsoleLevel.Info, "job", "Job started."));
            log.Write(new ConsoleEvent(Start.AddSeconds(5), ConsoleLevel.Error, "heaven", "Crash while running the test."));
            Assert.Equal(Path.Combine(Logs, "2026-12-06 14-05-33 GPU-0123 Galax GTX 750 Slim OC"), log.Folder);
        }

        var lines = File.ReadAllLines(Path.Combine(Logs, "2026-12-06 14-05-33 GPU-0123 Galax GTX 750 Slim OC", JobLog.FileName));
        Assert.Equal(2, lines.Length);
        Assert.Equal("[14:05:33] Info    job        Job started.", lines[0]);
        Assert.Contains("Error   heaven     Crash while running the test.", lines[1]);
    }

    [Fact]
    public void Only_the_last_10_jobs_are_kept()
    {
        for (var i = 0; i < 13; i++)
            JobLog.Start(Logs, Start.AddMinutes(i), $"card {i}").Dispose();
        Directory.CreateDirectory(Path.Combine(Logs, "not a job folder"));

        var kept = Directory.GetDirectories(Logs).Select(Path.GetFileName).Where(n => n!.StartsWith("2026")).OrderBy(n => n).ToList();

        Assert.Equal(10, kept.Count);
        Assert.Equal("2026-12-06 14-08-33 card 3", kept[0]);
        Assert.Equal("2026-12-06 14-17-33 card 12", kept[^1]);
        Assert.True(Directory.Exists(Path.Combine(Logs, "not a job folder")));
        Assert.Equal(Path.Combine(Logs, "2026-12-06 14-17-33 card 12", JobLog.FileName), JobLog.Latest(Logs));
    }

    [Fact]
    public void No_logs_means_no_latest() => Assert.Null(JobLog.Latest(Logs));

    [Fact]
    public void A_check_saves_what_it_saw_in_the_jobs_log_folder()
    {
        var folder = Path.Combine(_root, "job");
        Directory.CreateDirectory(folder);
        var config = new StepConfig { Id = "heaven", DisplayName = "Heaven", LocalFolder = _root, FileNameTemplate = "{model}" };
        var events = new List<JobEvent>();
        var context = new StepContext(new CardInfo("Galax", "GTX 750"), config, Path.Combine(_root, "staging"), new SyncProgress(events), diagnosticsFolder: folder);
        using var frame = new Bitmap(8, 8);

        var path = context.SaveDiagnostic(frame, "no-results-dialog.png");

        Assert.Equal(Path.Combine(folder, "heaven-no-results-dialog.png"), path);
        Assert.True(File.Exists(path));
        Assert.Contains(events.OfType<ConsoleEvent>(), e => e.Level == ConsoleLevel.Warning && e.Message.Contains(path));
    }

    [Fact]
    public void A_dimmer_note_left_by_a_crash_is_cleared_without_touching_other_windows()
    {
        var note = Path.Combine(_root, "hidden-dimmers.json");
        DimmerRecord.Write(note, [new DimmerWindow(new IntPtr(0x7FFF_0001), 999_999, "Dimmer")]);
        Assert.Single(DimmerRecord.Read(note));

        var restored = ScreenDimmers.RestoreAfterCrash(note);

        Assert.Empty(restored); // that handle is no window any more
        Assert.False(File.Exists(note));
        Assert.Empty(ScreenDimmers.RestoreAfterCrash(note));
    }

    private sealed class SyncProgress(List<JobEvent> sink) : IProgress<JobEvent>
    {
        public void Report(JobEvent value) => sink.Add(value);
    }
}
