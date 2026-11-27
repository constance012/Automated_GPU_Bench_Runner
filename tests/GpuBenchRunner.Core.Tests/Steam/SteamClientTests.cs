using GpuBenchRunner.Core.Steam;

namespace GpuBenchRunner.Core.Tests.Steam;

public sealed class SteamClientTests : IDisposable
{
    private const string Online = "\"users\"\n{\n\t\"76561190000000001\"\n\t{\n\t\t\"AccountName\"\t\t\"bench\"\n\t\t\"WantsOfflineMode\"\t\t\"0\"\n\t}\n}\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    public SteamClientTests() => Directory.CreateDirectory(Path.Combine(_root, "Steam", "config"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string SteamExe => Path.Combine(_root, "Steam", "steam.exe");

    private string LoginUsers => Path.Combine(_root, "Steam", "config", "loginusers.vdf");

    private string DataDir => Path.Combine(_root, "data");

    [Fact]
    public async Task A_running_online_Steam_is_closed_set_offline_and_started_again()
    {
        File.WriteAllText(LoginUsers, Online);
        var steam = new FakeSteam { Running = true };

        var outcome = await Client(steam).EnsureOfflineAsync(null, CancellationToken.None);

        Assert.Equal(SteamOfflineOutcome.SetOffline, outcome);
        Assert.Equal(["shutdown", "start"], steam.Calls);
        Assert.True(SteamLoginUsers.IsOffline(File.ReadAllText(LoginUsers)));
        Assert.Equal(Online, File.ReadAllText(Path.Combine(DataDir, SteamClient.BackupFileName)));
    }

    [Fact]
    public async Task Steam_already_offline_and_running_is_left_alone()
    {
        var offline = SteamLoginUsers.SetOffline(Online);
        File.WriteAllText(LoginUsers, offline);
        var steam = new FakeSteam { Running = true, Ready = true };

        var outcome = await Client(steam).EnsureOfflineAsync(null, CancellationToken.None);

        Assert.Equal(SteamOfflineOutcome.AlreadyOffline, outcome);
        Assert.Empty(steam.Calls);
        Assert.Equal(offline, File.ReadAllText(LoginUsers));
        Assert.False(File.Exists(Path.Combine(DataDir, SteamClient.BackupFileName)));
    }

    [Fact]
    public async Task A_closed_Steam_is_set_offline_and_started()
    {
        File.WriteAllText(LoginUsers, Online);
        var steam = new FakeSteam();

        await Client(steam).EnsureOfflineAsync(null, CancellationToken.None);

        Assert.Equal(["start"], steam.Calls);
        Assert.True(SteamLoginUsers.IsOffline(File.ReadAllText(LoginUsers)));
    }

    [Fact]
    public async Task A_Steam_that_wont_exit_is_not_edited()
    {
        File.WriteAllText(LoginUsers, Online);
        var steam = new FakeSteam { Running = true, IgnoresShutdown = true };
        var client = new SteamClient(SteamExe, DataDir, steam) { ExitTimeout = TimeSpan.FromMilliseconds(600) };

        await Assert.ThrowsAsync<TimeoutException>(() => client.EnsureOfflineAsync(null, CancellationToken.None));
        Assert.Equal(Online, File.ReadAllText(LoginUsers));
    }

    [Fact]
    public async Task No_signed_in_account_is_an_error()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Client(new FakeSteam()).EnsureOfflineAsync(null, CancellationToken.None));
        Assert.Contains("sign in to Steam once", error.Message);
    }

    [Fact]
    public async Task An_offline_Steam_that_runs_is_ready_without_a_signed_in_account()
    {
        // In offline mode Steam leaves ActiveUser at 0: only its registered process counts.
        File.WriteAllText(LoginUsers, SteamLoginUsers.SetOffline(Online));
        var steam = new FakeSteam { Running = true, ReadyAfterChecks = 3 };
        var progress = new List<string>();

        await Client(steam).EnsureOfflineAsync(progress.Add, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(steam.Calls);
        Assert.Equal(["Waiting for Steam to start."], progress);
    }

    [Fact]
    public async Task A_Steam_that_never_starts_times_out_with_a_message()
    {
        File.WriteAllText(LoginUsers, SteamLoginUsers.SetOffline(Online));
        var steam = new FakeSteam { Running = true, ReadyAfterChecks = int.MaxValue };
        var client = new SteamClient(SteamExe, DataDir, steam) { ReadyTimeout = TimeSpan.FromMilliseconds(600) };

        var error = await Assert.ThrowsAsync<TimeoutException>(() => client.EnsureOfflineAsync(null, CancellationToken.None));
        Assert.Contains("Steam did not start", error.Message);
    }

    private SteamClient Client(FakeSteam steam) => new(SteamExe, DataDir, steam) { StartSettle = TimeSpan.Zero };

    /// <summary>Exits at once when asked, signs in at once when started.</summary>
    private sealed class FakeSteam : ISteamProcess
    {
        public bool Running { get; set; }

        public bool Ready { get; set; }

        public bool IgnoresShutdown { get; init; }

        /// <summary>Becomes ready by itself after this many checks (Steam registering itself a little later).</summary>
        public int ReadyAfterChecks { get; init; }

        private int _checks;

        public List<string> Calls { get; } = [];

        public bool IsRunning() => Running;

        public bool IsReady() => Ready || (ReadyAfterChecks > 0 && ++_checks >= ReadyAfterChecks);

        public void Shutdown(string steamExe)
        {
            Calls.Add("shutdown");
            if (!IgnoresShutdown)
                Running = Ready = false;
        }

        public void StartSilent(string steamExe)
        {
            Calls.Add("start");
            Running = Ready = true;
        }
    }
}
