using System.ComponentModel;
using System.Diagnostics;

namespace GpuBenchRunner.Upload;

public enum TeraBoxState
{
    /// <summary>No client path in the config: screenshots are saved but not uploaded.</summary>
    NotSet,

    /// <summary>The configured client executable does not exist.</summary>
    NotFound,

    /// <summary>The client is installed but not running (only from <see cref="TeraBoxClient.Check"/>).</summary>
    NotRunning,

    /// <summary>The client was already running.</summary>
    Running,

    /// <summary>The client was not running and has been started.</summary>
    Started,

    /// <summary>Starting the client failed or it did not come up in time.</summary>
    StartFailed,
}

public sealed record TeraBoxStatus(TeraBoxState State, string Message)
{
    /// <summary>True when the client runs, so its folder backup uploads the synced folders.</summary>
    public bool IsRunning => State is TeraBoxState.Running or TeraBoxState.Started;
}

/// <summary>A running process: its name (no extension) and its executable path when it can be read.</summary>
public sealed record ClientProcess(string Name, string? Path);

/// <summary>
/// Keeps the TeraBox desktop client running. Its folder backup uploads the synced folders, so the runner only starts
/// it when it is not running (it does not start with Windows). The client is started as the signed-in user, not as
/// administrator, even though the runner itself is elevated.
/// </summary>
/// <remarks>
/// TeraBox is a launcher (<c>terabox.exe</c>) plus the app (<c>teraboxunite.exe</c>) and helpers. It counts as running
/// when a process from the client's folder whose name starts like the launcher's is up, except the helpers listed in
/// <see cref="Helpers"/>: <c>TeraBoxWebService.exe</c> starts at Windows sign-in on its own, without the client.
/// </remarks>
public sealed class TeraBoxClient
{
    /// <summary>Processes in TeraBox's folder that run without the client itself.</summary>
    public static readonly IReadOnlyList<string> Helpers =
        ["TeraBoxWebService", "crashpad_handler", "BugReport", "HelpUtility", "ChromeNativeMessagingHost"];

    private readonly string _exePath;
    private readonly Func<IReadOnlyList<ClientProcess>> _listProcesses;
    private readonly Action<string> _launch;
    private readonly TimeSpan _startTimeout;
    private readonly TimeSpan _pollInterval;

    /// <param name="exePath">The client executable, e.g. <c>I:\TeraBox\terabox.exe</c>; empty when not set.</param>
    /// <param name="launchAsUser">
    /// True when the runner is elevated: the client is then started through Explorer, so it runs as the signed-in user
    /// instead of inheriting administrator rights.
    /// </param>
    /// <param name="listProcesses">Lists running processes; tests pass a fake.</param>
    /// <param name="launch">Starts the client; tests pass a fake.</param>
    public TeraBoxClient(
        string? exePath,
        bool launchAsUser,
        Func<IReadOnlyList<ClientProcess>>? listProcesses = null,
        Action<string>? launch = null,
        TimeSpan? startTimeout = null,
        TimeSpan? pollInterval = null)
    {
        _exePath = exePath?.Trim() ?? string.Empty;
        _listProcesses = listProcesses ?? ListProcesses;
        _launch = launch ?? (path => Launch(path, launchAsUser));
        _startTimeout = startTimeout ?? TimeSpan.FromSeconds(30);
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(1);
    }

    public string ExePath => _exePath;

    /// <summary>True when a TeraBox client process from the configured folder is running.</summary>
    public bool IsRunning()
    {
        if (_exePath.Length == 0)
            return false;

        var prefix = System.IO.Path.GetFileNameWithoutExtension(_exePath);
        var folder = FolderOf(_exePath);
        return _listProcesses().Any(p =>
            p.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            !Helpers.Contains(p.Name, StringComparer.OrdinalIgnoreCase) &&
            (p.Path is null || string.Equals(FolderOf(p.Path), folder, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Only checks: running, or why not. Never starts anything.</summary>
    public TeraBoxStatus Check()
    {
        if (_exePath.Length == 0)
            return new(TeraBoxState.NotSet, "No TeraBox client is set: screenshots are saved but not uploaded.");
        if (!File.Exists(_exePath))
            return new(TeraBoxState.NotFound, $"TeraBox client not found: {_exePath}. Screenshots are saved but not uploaded.");
        return IsRunning()
            ? new(TeraBoxState.Running, "TeraBox is running; its folder backup uploads the screenshots.")
            : new(TeraBoxState.NotRunning, "TeraBox is not running: screenshots are saved but not uploaded until it runs.");
    }

    /// <summary>Starts the client unless it is already running, then waits until it is up.</summary>
    public async Task<TeraBoxStatus> EnsureRunningAsync(CancellationToken cancellationToken = default)
    {
        var status = Check();
        if (status.State is TeraBoxState.NotSet or TeraBoxState.NotFound or TeraBoxState.Running)
            return status;

        try
        {
            _launch(_exePath);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new(TeraBoxState.StartFailed, $"Could not start TeraBox ({_exePath}): {ex.Message}");
        }

        var deadline = DateTime.UtcNow + _startTimeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
            if (IsRunning())
                return new(TeraBoxState.Started, "TeraBox started; its folder backup uploads the screenshots.");
        }

        return new(TeraBoxState.StartFailed,
            $"TeraBox did not start within {_startTimeout.TotalSeconds:0} s ({_exePath}). Start it by hand so the screenshots are uploaded.");
    }

    /// <summary>
    /// Brings up the client: starts it when it is not running (and waits for it), or launches it again when it is,
    /// which makes TeraBox show its existing window (it stays a single instance, even from the tray).
    /// </summary>
    public async Task<TeraBoxStatus> OpenAsync(CancellationToken cancellationToken = default)
    {
        var status = Check();
        if (status.State != TeraBoxState.Running)
            return await EnsureRunningAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _launch(_exePath);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new(TeraBoxState.Running, $"TeraBox is running, but its window could not be brought up: {ex.Message}");
        }

        return new(TeraBoxState.Running, "TeraBox window brought to the front.");
    }

    private static string FolderOf(string path)
    {
        try
        {
            return System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))?.TrimEnd('\\', '/') ?? string.Empty;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Empty;
        }
    }

    private static IReadOnlyList<ClientProcess> ListProcesses()
    {
        var list = new List<ClientProcess>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                string? path = null;
                try
                {
                    // Reading another process's path only works for some processes; the name is enough otherwise.
                    if (process.ProcessName.StartsWith("terabox", StringComparison.OrdinalIgnoreCase))
                        path = process.MainModule?.FileName;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    path = null;
                }

                list.Add(new ClientProcess(process.ProcessName, path));
            }
        }

        return list;
    }

    /// <summary>
    /// Starts the client. Elevated, it goes through Explorer, which runs it as the signed-in user like a double-click,
    /// so TeraBox does not inherit the runner's administrator rights.
    /// </summary>
    private static void Launch(string exePath, bool asUser)
    {
        var startInfo = asUser
            ? new ProcessStartInfo("explorer.exe", $"\"{exePath}\"") { UseShellExecute = false }
            : new ProcessStartInfo(exePath) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exePath) ?? string.Empty };
        Process.Start(startInfo)?.Dispose();
    }
}
