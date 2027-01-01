using System.Text.Json;
using System.Text.Json.Serialization;
using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>Where a driver install stopped for a restart.</summary>
public enum DriverInstallPhase
{
    /// <summary>Restarted into Safe Mode: DDU runs there, then Windows restarts normally.</summary>
    CleanInSafeMode,

    /// <summary>DDU has run and Windows restarted: the package installs now.</summary>
    Install,
}

/// <summary>
/// A driver install across restarts, saved as <c>driver-install.json</c> in the data folder before each restart and
/// deleted when the install ends.
/// </summary>
public sealed record DriverInstallState
{
    public const string FileName = "driver-install.json";

    public required DriverInstallPhase Phase { get; init; }

    /// <summary>The cached package (<see cref="DriverPackage.Id"/>).</summary>
    public required string PackageId { get; init; }

    public required string HardwareId { get; init; }

    public required string CardName { get; init; }

    /// <summary>The vendor whose driver DDU removes: the card's own, never another vendor's.</summary>
    [JsonIgnore]
    public DriverVendor? CleanVendor => HardwareIds.VendorOf(HardwareId);

    public DateTime StartedUtc { get; init; }

    public static string PathIn(string dataFolder) => Path.Combine(dataFolder, FileName);

    public static DriverInstallState? Load(string dataFolder)
    {
        var path = PathIn(dataFolder);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<DriverInstallState>(File.ReadAllText(path), ConfigLoader.JsonOptions) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(string dataFolder)
    {
        Directory.CreateDirectory(dataFolder);
        var path = PathIn(dataFolder);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, ConfigLoader.JsonOptions));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public static void Delete(string dataFolder)
    {
        var path = PathIn(dataFolder);
        if (File.Exists(path))
            File.Delete(path);
    }
}

/// <summary>
/// The scheduled task that starts the runner after a restart, at the operator's sign-in (by hand or by Autologon),
/// with administrator rights so no UAC prompt is needed. Removed when the install ends.
/// </summary>
public static class ResumeTask
{
    public const string TaskName = "GpuBenchRunner driver install";

    /// <summary>The argument the runner is started with after a restart (it resumes from the state file either way).</summary>
    public const string Argument = "--driver-resume";

    internal static IReadOnlyList<string> CreateArguments(string exe, string user) =>
    [
        "/Create", "/F", "/TN", TaskName, "/SC", "ONLOGON", "/RL", "HIGHEST", "/IT", "/RU", user,
        "/TR", $"\"{exe}\" {Argument}",
    ];

    public static async Task RegisterAsync(string exe, CancellationToken cancellationToken)
    {
        var user = $"{Environment.UserDomainName}\\{Environment.UserName}";
        var result = await SystemCommands.RunAsync(SystemCommands.System32("schtasks.exe"), CreateArguments(exe, user), TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            throw new DriverPackageException($"The runner could not set itself to start after the restart (schtasks): {result.Output}");
    }

    public static async Task RemoveAsync(CancellationToken cancellationToken) =>
        await SystemCommands.RunAsync(SystemCommands.System32("schtasks.exe"), ["/Delete", "/F", "/TN", TaskName], TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
}
