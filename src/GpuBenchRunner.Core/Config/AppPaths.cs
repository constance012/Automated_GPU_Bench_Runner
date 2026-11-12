namespace GpuBenchRunner.Core.Config;

/// <summary>
/// Where the runner keeps files. The release folder only holds the exe and <c>config\config.example.json</c>, so it
/// can be replaced, moved or deleted freely; everything this PC changes lives in <see cref="UserDataDir"/>.
/// </summary>
public static class AppPaths
{
    /// <summary><c>config</c> next to the exe: the example config shipped with each release.</summary>
    public static string ExampleConfigDir => Path.Combine(AppContext.BaseDirectory, "config");

    /// <summary>Set this environment variable to use another settings folder, e.g. for a test run on a dev PC.</summary>
    public const string DataDirVariable = "GPUBENCHRUNNER_DATA_DIR";

    /// <summary>
    /// <c>%LocalAppData%\GpuBenchRunner</c>: <c>config.local.json</c> (paths, folders, options picked in the form),
    /// <c>form-history.json</c> (autofill) and the default staging folder. Survives updating or deleting the runner.
    /// <see cref="DataDirVariable"/> overrides it.
    /// </summary>
    public static string UserDataDir =>
        Environment.GetEnvironmentVariable(DataDirVariable) is { Length: > 0 } custom
            ? Environment.ExpandEnvironmentVariables(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GpuBenchRunner");

    /// <summary>
    /// Moves <c>config.local.json</c> and <c>form-history.json</c> from an older runner's <c>config</c> folder into
    /// <paramref name="userDataDir"/>. A file already in <paramref name="userDataDir"/> is never overwritten; the old
    /// copy is then left where it is. Returns the names of the files moved.
    /// </summary>
    public static IReadOnlyList<string> MigrateUserFiles(string oldConfigDir, string userDataDir)
    {
        var moved = new List<string>();
        foreach (var name in new[] { ConfigLoader.LocalFileName, FormHistory.FileName })
        {
            var source = Path.Combine(oldConfigDir, name);
            var target = Path.Combine(userDataDir, name);
            if (!File.Exists(source) || File.Exists(target))
                continue;

            Directory.CreateDirectory(userDataDir);
            File.Move(source, target);
            moved.Add(name);
        }

        return moved;
    }
}
