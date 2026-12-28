using System.IO.Compression;
using GpuBenchRunner.Core.Updates;

namespace GpuBenchRunner.Core.Tests.Updates;

/// <summary>The helper on a pretend runner folder: every "exe" is a text file naming its build.</summary>
public sealed class UpdateHelperTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly RunnerFolder _folder;
    private readonly FakeHost _host = new();

    public UpdateHelperTests()
    {
        FileMoves.Patience = TimeSpan.FromMilliseconds(300);
        _folder = new RunnerFolder(_temp.Path);
        Write("", "v2", "config\\config.example.json", RunnerFolder.ExeName);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task An_update_replaces_the_files_and_keeps_the_old_ones()
    {
        Write("update\\new", "v3", "config\\config.example.json", RunnerFolder.ExeName, "LICENSE");

        var result = await Run(UpdateKind.Update);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("v3", Read(RunnerFolder.ExeName));
        Assert.Equal("v3", Read("config\\config.example.json"));
        Assert.Equal("v3", Read("LICENSE"));
        Assert.Equal("v2", Read("previous\\" + RunnerFolder.ExeName));
        Assert.Equal("v2", Read("previous\\config\\config.example.json"));
        Assert.Equal(["v3"], _host.Started);
        Assert.Equal(result, UpdateResult.Load(_folder));
    }

    [Fact]
    public async Task Only_the_build_right_before_is_kept()
    {
        Write("previous", "v1", "config\\config.example.json", RunnerFolder.ExeName, "v1-only.txt");
        Write("update\\new", "v3", "config\\config.example.json", RunnerFolder.ExeName);

        await Run(UpdateKind.Update);

        Assert.Equal("v2", Read("previous\\" + RunnerFolder.ExeName));
        Assert.False(File.Exists(Path.Combine(_folder.Previous, "v1-only.txt")));
        Assert.False(Directory.Exists(_folder.Previous + ".old"));
    }

    [Fact]
    public async Task A_new_build_that_does_not_open_is_taken_out_again()
    {
        Write("previous", "v1", RunnerFolder.ExeName);
        Write("update\\new", "v3", "config\\config.example.json", RunnerFolder.ExeName, "LICENSE");
        _host.Problem = "it closed by itself";

        var result = await Run(UpdateKind.Update);

        Assert.False(result.Succeeded);
        Assert.Contains("did not open", result.Message);
        Assert.Equal("v2", Read(RunnerFolder.ExeName));
        Assert.Equal("v2", Read("config\\config.example.json"));
        Assert.False(File.Exists(Path.Combine(_folder.Folder, "LICENSE")));
        Assert.Equal("v1", Read("previous\\" + RunnerFolder.ExeName));
        Assert.Equal(["v3", "v2"], _host.Started);
    }

    [Fact]
    public async Task A_first_update_that_fails_leaves_nothing_to_roll_back_to()
    {
        Write("update\\new", "v3", RunnerFolder.ExeName);
        _host.Problem = "it closed by itself";

        await Run(UpdateKind.Update);

        Assert.False(Directory.Exists(_folder.Previous));
    }

    [Fact]
    public async Task A_file_in_use_leaves_the_runner_as_it_was()
    {
        Write("previous", "v1", RunnerFolder.ExeName);
        Write("update\\new", "v3", "config\\config.example.json", RunnerFolder.ExeName);
        UpdateResult result;
        using (new FileStream(_folder.Exe, FileMode.Open, FileAccess.Read, FileShare.Read)) // no rename allowed
        {
            result = await Run(UpdateKind.Update);
        }

        Assert.False(result.Succeeded);
        Assert.Equal("v2", Read(RunnerFolder.ExeName));
        Assert.Equal("v2", Read("config\\config.example.json"));
        Assert.Equal("v1", Read("previous\\" + RunnerFolder.ExeName));
        Assert.Equal(["v2"], _host.Started);
    }

    [Fact]
    public async Task Rolling_back_returns_the_previous_build_and_keeps_none()
    {
        Write("previous", "v1", "config\\config.example.json", RunnerFolder.ExeName);

        var result = await Run(UpdateKind.RollBack);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("v1", Read(RunnerFolder.ExeName));
        Assert.Equal("v1", Read("config\\config.example.json"));
        Assert.False(Directory.Exists(_folder.Previous));
        Assert.False(Directory.Exists(_folder.Previous + ".old"));
    }

    [Fact]
    public async Task A_previous_build_that_does_not_open_stays_the_previous_one()
    {
        Write("previous", "v1", "config\\config.example.json", RunnerFolder.ExeName);
        _host.Problem = "its window did not appear";

        var result = await Run(UpdateKind.RollBack);

        Assert.False(result.Succeeded);
        Assert.Equal("v2", Read(RunnerFolder.ExeName));
        Assert.Equal("v1", Read("previous\\" + RunnerFolder.ExeName));
        Assert.Equal("v1", Read("previous\\config\\config.example.json"));
    }

    [Fact]
    public async Task Nothing_changes_while_the_runner_stays_open()
    {
        Write("update\\new", "v3", RunnerFolder.ExeName);
        _host.Closes = false;

        var result = await Run(UpdateKind.Update);

        Assert.False(result.Succeeded);
        Assert.Equal("v2", Read(RunnerFolder.ExeName));
        Assert.Empty(_host.Started);
    }

    [Theory]
    [InlineData("1.5.0", true)]
    [InlineData("1.4.0", false)] // the zip holds another version than its release says
    public void An_unpacked_zip_must_hold_the_offered_version(string inZip, bool accepted)
    {
        var folder = new RunnerFolder(_temp.Path, exe => BuildVersion.Parse(File.ReadAllText(exe)));
        Zip(("GpuBenchRunner.exe", inZip), ("config/config.example.json", "{}"));

        if (accepted)
            Assert.Equal(new Version(1, 5, 0), folder.Unpack(Offer).Version);
        else
            Assert.Throws<UpdateException>(() => folder.Unpack(Offer));
    }

    [Fact]
    public void A_zip_without_the_runner_or_that_is_no_zip_is_refused()
    {
        Zip(("readme.txt", "hello"));
        Assert.Throws<UpdateException>(() => _folder.Unpack(Offer));

        File.WriteAllText(_folder.Zip, "not a zip");
        Assert.Throws<UpdateException>(() => _folder.Unpack(Offer));
    }

    [Fact]
    public void A_build_with_its_dlls_beside_it_is_never_updated()
    {
        Assert.True(_folder.CanUpdate);
        Write("", "dev", "GpuBenchRunner.dll");
        Assert.False(_folder.CanUpdate);
    }

    private static UpdateOffer Offer => new(
        new RunnerRelease(new Version(1, 5, 0), "v1.5.0", false, "", new Uri("https://example.test"), 0, null), new string('a', 40));

    private void Zip(params (string Name, string Text)[] files)
    {
        Directory.CreateDirectory(_folder.Update);
        using var zip = ZipFile.Open(_folder.Zip, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
    }

    private Task<UpdateResult> Run(UpdateKind kind) =>
        new UpdateHelper(_host).RunAsync(new UpdatePlan(kind, _temp.Path, 1, "the old build", "the new build"));

    private void Write(string folder, string text, params string[] files)
    {
        foreach (var file in files)
        {
            var path = Path.Combine(_temp.Path, folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }

    private string Read(string file) => File.ReadAllText(Path.Combine(_temp.Path, file));

    private sealed class FakeHost : IRunnerHost
    {
        public bool Closes { get; set; } = true;
        public string? Problem { get; set; }
        public List<string> Started { get; } = [];

        public Task<bool> WaitForExitAsync(int processId, TimeSpan timeout) => Task.FromResult(Closes);

        public Task<string?> StartAndConfirmAsync(string exe, TimeSpan timeout)
        {
            Start(exe);
            return Task.FromResult(Problem);
        }

        public void Start(string exe) => Started.Add(File.ReadAllText(exe));
    }
}
