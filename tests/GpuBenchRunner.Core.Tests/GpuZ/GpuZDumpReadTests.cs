using System.Diagnostics;
using GpuBenchRunner.Core.GpuZ;

namespace GpuBenchRunner.Core.Tests.GpuZ;

/// <summary>Reading a dump GPU-Z has just written, while something else may still hold it.</summary>
public sealed class GpuZDumpReadTests : IDisposable
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(20);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", "GpuZDump-" + Guid.NewGuid().ToString("N"));
    private readonly string _xml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "GpuZ", "single_card.xml"));

    public GpuZDumpReadTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Dump => Path.Combine(_folder, "dump.xml");

    [Fact]
    public async Task A_dump_still_held_open_for_writing_is_read()
    {
        // What File.ReadAllText refuses: another process has it open with write access (GPU-Z closing, a scanner).
        File.WriteAllText(Dump, _xml);
        using var writer = new FileStream(Dump, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

        var card = Assert.Single(await GpuZDump.LoadWhenReadyAsync(Dump, TimeSpan.FromSeconds(5), Fast));

        Assert.Equal("NVIDIA GeForce GTX 750", card.Name);
    }

    [Fact]
    public async Task A_dump_locked_for_a_moment_is_read_once_released()
    {
        File.WriteAllText(Dump, _xml);
        var locked = new FileStream(Dump, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        _ = Task.Delay(300).ContinueWith(_ => locked.Dispose(), TaskScheduler.Default);

        var cards = await GpuZDump.LoadWhenReadyAsync(Dump, TimeSpan.FromSeconds(5), Fast);

        Assert.Single(cards);
    }

    [Fact]
    public async Task A_half_written_dump_is_read_again_until_it_is_whole()
    {
        File.WriteAllText(Dump, _xml[..(_xml.Length / 2)]);
        _ = Task.Delay(300).ContinueWith(_ => File.WriteAllText(Dump, _xml), TaskScheduler.Default);

        var cards = await GpuZDump.LoadWhenReadyAsync(Dump, TimeSpan.FromSeconds(5), Fast);

        Assert.Single(cards);
    }

    [Fact]
    public async Task A_dump_that_shows_up_late_is_waited_for()
    {
        _ = Task.Delay(300).ContinueWith(_ => File.WriteAllText(Dump, _xml), TaskScheduler.Default);

        var cards = await GpuZDump.LoadWhenReadyAsync(Dump, TimeSpan.FromSeconds(5), Fast);

        Assert.Single(cards);
    }

    [Fact]
    public async Task A_dump_locked_for_good_names_the_process_holding_it()
    {
        File.WriteAllText(Dump, _xml);
        using var locked = new FileStream(Dump, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var error = await Assert.ThrowsAsync<IOException>(() => GpuZDump.LoadWhenReadyAsync(Dump, TimeSpan.FromMilliseconds(300), Fast));

        using var self = Process.GetCurrentProcess();
        Assert.Contains($"held by {self.ProcessName}.exe (PID {self.Id})", error.Message);
    }

    [Fact]
    public async Task A_dump_that_never_shows_up_is_reported_as_missing()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => GpuZDump.LoadWhenReadyAsync(Dump, TimeSpan.FromMilliseconds(200), Fast));
    }

    [Fact]
    public async Task A_dump_that_never_becomes_whole_xml_is_a_format_error()
    {
        File.WriteAllText(Dump, "<gpuz_dump><card>");

        await Assert.ThrowsAsync<FormatException>(() => GpuZDump.LoadWhenReadyAsync(Dump, TimeSpan.FromMilliseconds(200), Fast));
    }

    [Fact]
    public void Each_run_gets_a_new_dump_path_and_old_dumps_are_cleared()
    {
        var old = Path.Combine(_folder, "gpuz_dump_old.xml");
        var legacy = Path.Combine(_folder, "gpuz_dump.xml");
        var held = Path.Combine(_folder, "gpuz_dump_held.xml");
        File.WriteAllText(old, _xml);
        File.WriteAllText(legacy, _xml);
        File.WriteAllText(held, _xml);
        using var locked = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None);

        var first = GpuZDump.NewDumpPath(_folder);
        var second = GpuZDump.NewDumpPath(_folder);

        Assert.NotEqual(first, second);
        Assert.Equal(_folder, Path.GetDirectoryName(first));
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(legacy));
        Assert.True(File.Exists(held)); // still held: left for a later run, no error
    }
}
