using System.Diagnostics;
using Microsoft.Win32;

namespace GpuBenchRunner.Core.Steam;

/// <summary>The Steam client as the Game step sees it; a fake in tests.</summary>
public interface ISteamProcess
{
    bool IsRunning();

    /// <summary>True once Steam has signed its account in (online or offline) and games can reach it.</summary>
    bool IsSignedIn();

    /// <summary>Asks Steam to exit (<c>steam.exe -shutdown</c>); returns at once.</summary>
    void Shutdown(string steamExe);

    /// <summary>Starts Steam in the tray, without its window (<c>steam.exe -silent</c>).</summary>
    void StartSilent(string steamExe);
}

/// <summary>The real Steam client.</summary>
public sealed class SteamProcess : ISteamProcess
{
    public bool IsRunning() => Process.GetProcessesByName("steam").Length > 0;

    /// <summary>
    /// Steam writes its process ID and signed-in account to <c>HKCU\Software\Valve\Steam\ActiveProcess</c>
    /// (<c>pid</c>, <c>ActiveUser</c>); the account is 0 until it has signed in.
    /// </summary>
    public bool IsSignedIn()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
        if (key?.GetValue("ActiveUser") is not int user || user == 0 || key.GetValue("pid") is not int pid || pid == 0)
            return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false; // that Steam has exited
        }
    }

    public void Shutdown(string steamExe) => Start(steamExe, "-shutdown");

    public void StartSilent(string steamExe) => Start(steamExe, "-silent");

    private static void Start(string steamExe, string args)
    {
        using var process = Process.Start(new ProcessStartInfo(steamExe, args)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(steamExe) ?? string.Empty,
        });
    }
}

/// <summary>What <see cref="SteamClient.EnsureOfflineAsync"/> did.</summary>
public enum SteamOfflineOutcome
{
    /// <summary>Steam was already set to offline (and is running now).</summary>
    AlreadyOffline,

    /// <summary>Offline mode was set; Steam was started (closed first if it ran).</summary>
    SetOffline,
}

/// <summary>
/// Puts Steam in offline mode and makes sure it runs before a game starts. Already set to offline: Steam is only
/// started when it isn't running. Otherwise a running Steam is asked to exit (it rewrites <c>loginusers.vdf</c> while
/// it runs), the file is set to offline (the old one copied to <c>loginusers.vdf.bak</c> in the runner's data folder),
/// and Steam is started in the tray. Steam is left offline afterwards: Go Online in its menu brings it back.
/// </summary>
public sealed class SteamClient(string steamExe, string backupDir, ISteamProcess? process = null)
{
    public const string BackupFileName = "loginusers.vdf.bak";

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);

    private readonly ISteamProcess _process = process ?? new SteamProcess();

    public TimeSpan ExitTimeout { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan SignInTimeout { get; init; } = TimeSpan.FromSeconds(120);

    public string SteamDir => Path.GetDirectoryName(steamExe) ?? string.Empty;

    public async Task<SteamOfflineOutcome> EnsureOfflineAsync(Action<string>? progress, CancellationToken cancellationToken)
    {
        var path = SteamLoginUsers.PathFor(SteamDir);
        if (!File.Exists(path))
            throw new InvalidOperationException($"Steam has no signed-in account ({path} is missing): sign in to Steam once.");

        var outcome = SteamOfflineOutcome.AlreadyOffline;
        if (SteamLoginUsers.IsOffline(File.ReadAllText(path)) != true)
        {
            if (_process.IsRunning())
            {
                progress?.Invoke("Closing Steam to put it in offline mode.");
                _process.Shutdown(steamExe);
                if (!await WaitAsync(() => !_process.IsRunning(), ExitTimeout, cancellationToken).ConfigureAwait(false))
                    throw new TimeoutException($"Steam did not exit within {ExitTimeout.TotalSeconds:0} s, so it was not put in offline mode.");
            }

            // Read again now that Steam has exited: it may have rewritten the file on the way out.
            var text = File.ReadAllText(path);
            Directory.CreateDirectory(backupDir);
            File.Copy(path, Path.Combine(backupDir, BackupFileName), overwrite: true);
            File.WriteAllText(path, SteamLoginUsers.SetOffline(text));
            outcome = SteamOfflineOutcome.SetOffline;
            progress?.Invoke("Steam set to offline mode.");
        }

        if (!_process.IsRunning())
        {
            progress?.Invoke("Starting Steam in the tray.");
            _process.StartSilent(steamExe);
        }

        if (!await WaitAsync(_process.IsSignedIn, SignInTimeout, cancellationToken).ConfigureAwait(false))
            throw new TimeoutException($"Steam did not sign in within {SignInTimeout.TotalSeconds:0} s.");

        return outcome;
    }

    private static async Task<bool> WaitAsync(Func<bool> condition, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(Poll, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }
}
