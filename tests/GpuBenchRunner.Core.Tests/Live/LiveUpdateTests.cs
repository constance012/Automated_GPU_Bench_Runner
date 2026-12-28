using System.Net.Http.Headers;
using GpuBenchRunner.Core.Updates;
using Xunit.Abstractions;

namespace GpuBenchRunner.Core.Tests.Live;

/// <summary>Runs only when <c>GPUBENCHRUNNER_LIVE_UPDATE</c> names an unzipped runner's folder; skipped otherwise.</summary>
public sealed class LiveUpdateFactAttribute : FactAttribute
{
    public const string Variable = "GPUBENCHRUNNER_LIVE_UPDATE";

    public LiveUpdateFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 } folder || !new RunnerFolder(folder).CanUpdate)
            Skip = $"Set {Variable} to a scratch copy of an unzipped runner to run the live update test.";
    }
}

/// <summary>
/// Updates a scratch copy of the runner to GitHub's latest release for real: check, download, swap, start. Build the
/// copy with an older version number (<c>dotnet publish … -p:Version=1.3.0</c>), set <c>GPUBENCHRUNNER_DATA_DIR</c> to a
/// scratch folder, and run from an elevated shell or with <c>__COMPAT_LAYER=RunAsInvoker</c>. The new runner stays open.
/// </summary>
public class LiveUpdateTests(ITestOutputHelper output)
{
    [LiveUpdateFact]
    public async Task A_runner_updates_itself_to_the_latest_release()
    {
        var folder = new RunnerFolder(Environment.GetEnvironmentVariable(LiveUpdateFactAttribute.Variable)!);
        var current = BuildVersion.OfExe(folder.Exe)!;
        using var http = new HttpClient();
        if (Environment.GetEnvironmentVariable("GPUBENCHRUNNER_GITHUB_TOKEN") is { Length: > 0 } token) // while the repo is private
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var releases = new GitHubReleases(http);

        var offer = await releases.CheckAsync(current, includeTestBuilds: false, CancellationToken.None);
        Assert.NotNull(offer);
        output.WriteLine($"{current} -> {offer.Name}, {offer.Release.ZipSize} bytes, SHA-256 {offer.Release.ZipSha256}");
        await releases.DownloadAsync(offer.Release, folder.Zip, null, CancellationToken.None);
        var build = folder.Unpack(offer);
        Assert.Equal(offer.Commit, build.Commit);

        new UpdatePlan(UpdateKind.Update, folder.Folder, int.MaxValue, current.ToString(), build.ToString()).Start();
        UpdateResult? result = null;
        for (var i = 0; i < 180 && (result = UpdateResult.Load(folder)) is null; i++)
            await Task.Delay(500);

        output.WriteLine(result?.Message ?? "no result");
        Assert.True(result?.Succeeded);
        Assert.Equal(build, BuildVersion.OfExe(folder.Exe));
        Assert.Equal(current, folder.PreviousVersion());
    }
}
