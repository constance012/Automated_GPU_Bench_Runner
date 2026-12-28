using System.Net;
using System.Security.Cryptography;
using System.Text;
using GpuBenchRunner.Core.Updates;

namespace GpuBenchRunner.Core.Tests.Updates;

public class GitHubReleasesTests
{
    private const string Built = "1111111111111111111111111111111111111111";
    private const string Other = "2222222222222222222222222222222222222222";
    private static readonly byte[] ZipBytes = Encoding.ASCII.GetBytes("a zip");

    [Theory]
    [InlineData("1.4.0+b3c08a2cfa71dd8ef6ec35699e7fb1d35c571b6f", "v1.4.0 (b3c08a2)")]
    [InlineData("1.4.0", "v1.4.0")]
    [InlineData("1.4.0+local", "v1.4.0")]
    public void Reads_the_version_and_commit_an_exe_carries(string text, string expected) =>
        Assert.Equal(expected, BuildVersion.Parse(text)!.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.4")]
    [InlineData("nightly")]
    public void Text_without_a_full_version_is_no_build(string? text) => Assert.Null(BuildVersion.Parse(text));

    [Fact]
    public async Task A_higher_version_is_offered()
    {
        var offer = await Check("1.3.1", Built, tests: false, latest: Release("v1.4.0"), commits: ("v1.4.0", Other));

        Assert.Equal("v1.4.0 (2222222)", offer!.Name);
        Assert.False(offer.Release.IsTest);
    }

    [Theory]
    [InlineData("1.4.0", "v1.4.0", Built)] // the build in use, now released
    [InlineData("1.5.0", "v1.4.0", Other)] // a test build ahead of the last release
    public async Task The_newest_build_or_a_newer_one_gets_no_offer(string current, string latest, string commit) =>
        Assert.Null(await Check(current, Built, tests: false, latest: Release(latest), commits: (latest, commit)));

    [Fact]
    public async Task The_release_is_offered_to_an_earlier_test_build_of_the_same_version()
    {
        var offer = await Check("1.4.0", Built, tests: false, latest: Release("v1.4.0"), commits: ("v1.4.0", Other));

        Assert.Equal(Other, offer!.Commit);
    }

    [Fact]
    public async Task Test_builds_are_offered_only_when_asked_for()
    {
        var list = $"[{Release("v1.5.0-test", prerelease: true)},{Release("v1.4.0")}]";

        var withTests = await Check("1.4.0", Built, tests: true, list: list, commits: ("v1.5.0-test", Other));
        var without = await Check("1.4.0", Built, tests: false, latest: Release("v1.4.0"), commits: ("v1.4.0", Built));

        Assert.Equal("v1.5.0 test build (2222222)", withTests!.Name);
        Assert.Null(without);
    }

    [Fact]
    public async Task A_new_zip_under_the_same_test_tag_is_offered()
    {
        var list = $"[{Release("v1.5.0-test", prerelease: true)}]";

        Assert.NotNull(await Check("1.5.0", Built, tests: true, list: list, commits: ("v1.5.0-test", Other)));
        Assert.Null(await Check("1.5.0", Built, tests: true, list: list, commits: ("v1.5.0-test", Built)));
    }

    [Fact]
    public async Task Drafts_other_tags_and_releases_without_a_zip_are_skipped()
    {
        var list = $"[{Release("v9.0.0", draft: true)},{Release("nightly")},{Release("v1.6.0", asset: "notes.txt")},{Release("v1.4.0")},{Release("v1.10.0")}]";

        var offer = await Check("1.4.0", Built, tests: true, list: list, commits: ("v1.10.0", Other));

        Assert.Equal(new Version(1, 10, 0), offer!.Release.Version); // the highest version, not the highest text
    }

    [Fact]
    public async Task The_release_wins_over_a_test_build_of_the_same_version()
    {
        var list = $"[{Release("v1.5.0-test", prerelease: true)},{Release("v1.5.0")}]";

        var offer = await Check("1.4.0", Built, tests: true, list: list, commits: ("v1.5.0", Other));

        Assert.False(offer!.Release.IsTest);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "no release")]
    [InlineData(HttpStatusCode.Forbidden, "60 an hour")]
    [InlineData(HttpStatusCode.BadGateway, "502")]
    public async Task Refusals_are_explained(HttpStatusCode status, string expected)
    {
        var releases = new GitHubReleases(new HttpClient(new FakeGitHub(_ => new HttpResponseMessage(status))));

        var error = await Assert.ThrowsAsync<UpdateException>(() => releases.CheckAsync(Current("1.4.0", Built), false, default));

        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task A_download_that_matches_its_hash_is_kept()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "update", "download.zip");

        await Download(file, Convert.ToHexString(SHA256.HashData(ZipBytes)).ToLowerInvariant());

        Assert.Equal(ZipBytes, File.ReadAllBytes(file));
    }

    [Theory]
    [InlineData("00")]
    [InlineData(null)]
    public async Task A_download_that_cannot_be_trusted_leaves_no_file(string? hash)
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "download.zip");

        await Assert.ThrowsAsync<UpdateException>(() => Download(file, hash));

        Assert.False(File.Exists(file));
    }

    private static Task Download(string file, string? hash)
    {
        var releases = new GitHubReleases(new HttpClient(new FakeGitHub(_ => new HttpResponseMessage { Content = new ByteArrayContent(ZipBytes) })));
        var release = new RunnerRelease(new Version(1, 5, 0), "v1.5.0", false, "", new Uri("https://api.github.com/asset"), ZipBytes.Length, hash);
        return releases.DownloadAsync(release, file, null, default);
    }

    private static BuildVersion Current(string version, string commit) => new(Version.Parse(version), commit);

    private static Task<UpdateOffer?> Check(string current, string commit, bool tests, string? latest = null, string? list = null,
        (string Tag, string Commit) commits = default)
    {
        var releases = new GitHubReleases(new HttpClient(new FakeGitHub(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            var answer = path.EndsWith("/releases/latest") ? latest
                : path.Contains("/releases?") ? list
                : path.EndsWith($"/commits/{commits.Tag}") ? commits.Commit
                : null;
            return answer is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage { Content = new StringContent(answer) };
        })));
        return releases.CheckAsync(Current(current, commit), tests, default);
    }

    private static string Release(string tag, bool draft = false, bool prerelease = false, string? asset = null) =>
        $$"""
        {"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(prerelease ? "true" : "false")}},"body":"## Added",
         "assets":[{"name":"{{asset ?? $"GpuBenchRunner-{tag.Replace("-test", "")}-win-x64.zip"}}","url":"https://api.github.com/asset","size":5,"digest":"sha256:ab"}]}
        """;

    private sealed class FakeGitHub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("GpuBenchRunner", request.Headers.UserAgent.ToString());
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(answer(request));
        }
    }
}

/// <summary>A folder of its own under %TEMP%, deleted after the test.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("GpuBenchRunnerTests").FullName;

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
