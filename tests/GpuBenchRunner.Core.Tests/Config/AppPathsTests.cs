using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Tests.Config;

/// <summary>Settings live in %LocalAppData%, apart from the replaceable release folder.</summary>
public sealed class AppPathsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    private string ReleaseConfig => Path.Combine(_root, "Runner", "config");

    private string UserData => Path.Combine(_root, "LocalAppData", "GpuBenchRunner");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void User_data_and_staging_live_under_local_app_data()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(AppPaths.DataDirVariable)))
            Assert.Equal(Path.Combine(localAppData, "GpuBenchRunner"), AppPaths.UserDataDir);
        Assert.Equal(Path.Combine(AppPaths.UserDataDir, "staging"), AppConfig.DefaultStagingFolder);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "config"), AppPaths.ExampleConfigDir);
    }

    [Fact]
    public void Example_next_to_the_exe_and_settings_in_user_data_are_combined()
    {
        Directory.CreateDirectory(ReleaseConfig);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName),
            Path.Combine(ReleaseConfig, ConfigLoader.ExampleFileName));
        ConfigLoader.SetLocalStepValue(UserData, "furmark", "exePath", @"I:\Tools\FurMark_win64\furmark.exe");

        var (config, source) = ConfigLoader.Load(ReleaseConfig, UserData);

        Assert.Equal(@"I:\Tools\FurMark_win64\furmark.exe", config.GetStep("furmark")!.ExePath);
        Assert.Equal("--demo furmark-gl --width 1920 --height 1080", config.GetStep("furmark")!.Args);
        Assert.Contains(ReleaseConfig, source);
        Assert.Contains(UserData, source);
        Assert.False(File.Exists(Path.Combine(ReleaseConfig, ConfigLoader.LocalFileName)));
    }

    [Fact]
    public void Old_settings_next_to_the_exe_are_moved_to_user_data()
    {
        Directory.CreateDirectory(ReleaseConfig);
        File.WriteAllText(Path.Combine(ReleaseConfig, ConfigLoader.LocalFileName), "{ \"stagingFolder\": \"X\" }");
        File.WriteAllText(Path.Combine(ReleaseConfig, FormHistory.FileName), "{ \"brands\": [\"Galax\"] }");
        File.WriteAllText(Path.Combine(ReleaseConfig, ConfigLoader.ExampleFileName), "{}");

        var moved = AppPaths.MigrateUserFiles(ReleaseConfig, UserData);

        Assert.Equal([ConfigLoader.LocalFileName, FormHistory.FileName], moved);
        Assert.Equal(["Galax"], FormHistory.Load(UserData).Brands);
        Assert.Contains("\"X\"", File.ReadAllText(Path.Combine(UserData, ConfigLoader.LocalFileName)));
        Assert.Equal([ConfigLoader.ExampleFileName], Directory.GetFiles(ReleaseConfig).Select(Path.GetFileName));
    }

    [Fact]
    public void Migration_never_overwrites_settings_already_in_user_data()
    {
        Directory.CreateDirectory(ReleaseConfig);
        Directory.CreateDirectory(UserData);
        File.WriteAllText(Path.Combine(ReleaseConfig, ConfigLoader.LocalFileName), "old");
        File.WriteAllText(Path.Combine(UserData, ConfigLoader.LocalFileName), "current");

        var moved = AppPaths.MigrateUserFiles(ReleaseConfig, UserData);

        Assert.Empty(moved);
        Assert.Equal("current", File.ReadAllText(Path.Combine(UserData, ConfigLoader.LocalFileName)));
        Assert.True(File.Exists(Path.Combine(ReleaseConfig, ConfigLoader.LocalFileName)));
    }

    [Fact]
    public void Nothing_to_migrate_is_fine()
    {
        Assert.Empty(AppPaths.MigrateUserFiles(ReleaseConfig, UserData));
        Assert.False(Directory.Exists(UserData));
    }
}
