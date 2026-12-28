using GpuBenchRunner.Core.Drivers;
using Xunit.Abstractions;

namespace GpuBenchRunner.Core.Tests.Live;

/// <summary>
/// Runs only when <c>GPUBENCHRUNNER_LIVE_DRIVER</c> names a downloaded NVIDIA or AMD driver installer (or unpacked
/// folder); skipped otherwise. It adds the package to a scratch cache (never the user's) and checks what was read.
/// </summary>
public sealed class LiveDriverFactAttribute : FactAttribute
{
    public const string Variable = "GPUBENCHRUNNER_LIVE_DRIVER";

    public LiveDriverFactAttribute()
    {
        var path = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(path) || !(File.Exists(path) || Directory.Exists(path)))
            Skip = $"Set {Variable} to a driver installer or folder to run the live driver test.";
    }
}

/// <summary>
/// <c>$env:GPUBENCHRUNNER_LIVE_DRIVER = 'C:\…\582.78-desktop-win10-win11-64bit-international-dch-whql.exe'; dotnet test --filter LiveDriver</c>.
/// Nothing is installed.
/// </summary>
public class LiveDriverTests(ITestOutputHelper output)
{
    [LiveDriverFact]
    public async Task A_real_package_is_unpacked_read_and_trimmed()
    {
        var source = Environment.GetEnvironmentVariable(LiveDriverFactAttribute.Variable)!;
        var folder = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerLiveDriver", Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var cache = DriverCache.Load(folder);
            var started = DateTime.UtcNow;
            var (package, added, _) = await DriverImport.AddAsync(cache, source, forWindows8: false, output.WriteLine, null, CancellationToken.None);
            output.WriteLine($"{package.Describe()} ({package.Version}, {package.Date}) in {(DateTime.UtcNow - started).TotalSeconds:0} s");
            output.WriteLine($"{package.HardwareIds.Count} hardware IDs, installer {package.Installer}, removed: {string.Join(", ", package.Removed)}");

            Assert.True(added);
            Assert.NotEmpty(package.HardwareIds);
            Assert.Equal("setup.exe", package.Installer, ignoreCase: true);
            Assert.Equal(package.Id, DriverCache.Load(folder).Packages.Single().Id);

            var root = cache.PathOf(package);
            if (package.Vendor == DriverVendor.Nvidia)
            {
                Assert.True(Directory.Exists(Path.Combine(root, "Display.Driver")));
                Assert.Equal("nv_dispi.inf", Path.GetFileName(Assert.Single(DriverInstaller.InfsForOtherCards(package.Vendor, root))), ignoreCase: true);
                Assert.True(Directory.Exists(Path.Combine(root, "HDAudio")));
                Assert.True(Directory.Exists(Path.Combine(root, "PhysX")));
                Assert.False(Directory.Exists(Path.Combine(root, "NvApp")));
                Assert.False(Directory.Exists(Path.Combine(root, "GFExperience")));
                Assert.DoesNotContain("<file name=\"${{EulaHtmlFile}}\"", File.ReadAllText(Path.Combine(root, "setup.cfg")));
            }
        }
        finally
        {
            DriverCache.TryDeleteFolder(folder);
        }
    }
}
