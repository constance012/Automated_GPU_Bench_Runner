using GpuBenchRunner.Upload;

namespace GpuBenchRunner.Core.Tests.Upload;

public sealed class TeraBoxClientTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", "TeraBox-" + Guid.NewGuid().ToString("N"));
    private readonly string _exe;

    public TeraBoxClientTests()
    {
        Directory.CreateDirectory(_folder);
        _exe = Path.Combine(_folder, "terabox.exe");
        File.WriteAllText(_exe, string.Empty); // only has to exist
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(10);

    private TeraBoxClient Client(Func<IReadOnlyList<ClientProcess>> processes, Action<string>? launch = null, string? exe = null) =>
        new(exe ?? _exe, launchAsUser: true, processes, launch ?? (_ => throw new InvalidOperationException("should not start")),
            startTimeout: TimeSpan.FromMilliseconds(200), pollInterval: Fast);

    [Fact]
    public void The_main_app_or_the_launcher_from_the_client_folder_counts_as_running()
    {
        Assert.True(Client(() => [new("teraboxunite", Path.Combine(_folder, "teraboxunite.exe"))]).IsRunning());
        Assert.True(Client(() => [new("terabox", Path.Combine(_folder, "terabox.exe"))]).IsRunning());
        Assert.True(Client(() => [new("TeraBoxUnite", null)]).IsRunning()); // path unreadable: the name is enough
    }

    [Fact]
    public void Helpers_and_other_folders_do_not_count()
    {
        // TeraBoxWebService starts at Windows sign-in without the client.
        Assert.False(Client(() => [new("TeraBoxWebService", Path.Combine(_folder, "TeraBoxWebService.exe"))]).IsRunning());
        Assert.False(Client(() => [new("crashpad_handler", Path.Combine(_folder, "crashpad_handler.exe"))]).IsRunning());
        Assert.False(Client(() => [new("teraboxunite", @"D:\Other\teraboxunite.exe")]).IsRunning());
        Assert.False(Client(() => [new("explorer", @"C:\Windows\explorer.exe")]).IsRunning());
    }

    [Fact]
    public async Task Already_running_is_left_alone()
    {
        var status = await Client(() => [new("teraboxunite", null)]).EnsureRunningAsync();

        Assert.Equal(TeraBoxState.Running, status.State);
        Assert.True(status.IsRunning);
    }

    [Fact]
    public async Task Not_running_is_started_and_waited_for()
    {
        var started = new List<string>();
        var running = false;
        var client = Client(
            () => running ? [new("teraboxunite", Path.Combine(_folder, "teraboxunite.exe"))] : [],
            path => { started.Add(path); running = true; });

        var status = await client.EnsureRunningAsync();

        Assert.Equal(TeraBoxState.Started, status.State);
        Assert.Equal([_exe], started);
    }

    [Fact]
    public async Task A_client_that_never_comes_up_is_reported()
    {
        var status = await Client(() => [], _ => { }).EnsureRunningAsync();

        Assert.Equal(TeraBoxState.StartFailed, status.State);
        Assert.Contains("did not start", status.Message);
        Assert.False(status.IsRunning);
    }

    [Fact]
    public async Task A_launch_error_is_reported_not_thrown()
    {
        var status = await Client(() => [], _ => throw new System.ComponentModel.Win32Exception("access denied")).EnsureRunningAsync();

        Assert.Equal(TeraBoxState.StartFailed, status.State);
        Assert.Contains("access denied", status.Message);
    }

    [Theory]
    [InlineData("", TeraBoxState.NotSet)]
    [InlineData("   ", TeraBoxState.NotSet)]
    [InlineData(@"Z:\Nowhere\terabox.exe", TeraBoxState.NotFound)]
    public async Task Missing_client_is_never_started(string exe, TeraBoxState expected)
    {
        var status = await Client(() => [], exe: exe).EnsureRunningAsync(); // the launcher throws if called

        Assert.Equal(expected, status.State);
        Assert.Contains("not uploaded", status.Message);
    }

    [Fact]
    public async Task Open_on_a_running_client_launches_it_again_to_show_its_window()
    {
        var launched = new List<string>();
        var client = Client(() => [new("teraboxunite", null)], launched.Add);

        var status = await client.OpenAsync();

        Assert.Equal(TeraBoxState.Running, status.State);
        Assert.Contains("brought to the front", status.Message);
        Assert.Equal([_exe], launched);
    }

    [Fact]
    public async Task Open_on_a_stopped_client_starts_it()
    {
        var running = false;
        var client = Client(() => running ? [new("teraboxunite", null)] : [], _ => running = true);

        var status = await client.OpenAsync();

        Assert.Equal(TeraBoxState.Started, status.State);
    }

    [Fact]
    public async Task Open_without_a_client_does_nothing()
    {
        var status = await Client(() => [], exe: "").OpenAsync(); // the launcher throws if called

        Assert.Equal(TeraBoxState.NotSet, status.State);
    }

    [Fact]
    public void Check_reports_not_running_without_starting()
    {
        var status = Client(() => []).Check(); // the launcher throws if called

        Assert.Equal(TeraBoxState.NotRunning, status.State);
    }
}
