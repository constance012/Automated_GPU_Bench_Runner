using GpuBenchRunner.Core.Drivers;
using Xunit.Abstractions;

namespace GpuBenchRunner.Core.Tests.Live;

/// <summary>Runs only when <c>GPUBENCHRUNNER_LIVE_NVIDIA</c> is 1, so a normal <c>dotnet test</c> never calls NVIDIA.</summary>
public sealed class LiveNvidiaTheoryAttribute : TheoryAttribute
{
    public const string Variable = "GPUBENCHRUNNER_LIVE_NVIDIA";

    public LiveNvidiaTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
            Skip = $"Set {Variable} to 1 to ask NVIDIA's driver lookup.";
    }
}

/// <summary>
/// <c>$env:GPUBENCHRUNNER_LIVE_NVIDIA = '1'; dotnet test --filter LiveNvidia</c>. Looks real cards up by device ID, as
/// the runner does for a card without a driver. Retired cards' last drivers are fixed, so their versions are checked.
/// </summary>
public class LiveNvidiaLookupTests(ITestOutputHelper output)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    [LiveNvidiaTheory]
    [InlineData("GeForce 7900 GTX", "0290", "309.08")]
    [InlineData("GeForce GTX 285", "05E3", "342.01")]
    [InlineData("GeForce GT 430", "0DE1", "391.35")]
    [InlineData("GeForce GTX 760", "1187", null)]
    [InlineData("GeForce GT 1030 (GP108)", "1D01", null)]
    [InlineData("Quadro P2000", "1C30", null)]
    [InlineData("GeForce RTX 4060", "2882", null)]
    public async Task A_cards_device_id_finds_its_newest_driver(string card, string device, string? version)
    {
        var driver = await new NvidiaDriverLookup(Http).LatestForDeviceAsync($@"PCI\VEN_10DE&DEV_{device}", CancellationToken.None);

        Assert.NotNull(driver);
        output.WriteLine($"{card}: {driver.Name} {driver.Version}, WHQL {driver.Whql}, Windows 8 {driver.ForWindows8}, {driver.SizeText}");
        Assert.True(driver.Whql);
        Assert.True(driver.SizeBytes > 100_000_000);
        if (version is not null)
            Assert.Equal(version, driver.Version);
    }
}
