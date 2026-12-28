using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GpuBenchRunner.Core.Updates;

/// <summary>An update that can't be checked, downloaded or put in place; the message is for the console.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// A release holding a runner zip. A test build is a pre-release tagged <c>vX.Y.Z-test</c>, whose zip is replaced and
/// whose tag is moved with every new build, until it becomes the release <c>vX.Y.Z</c> with the same zip.
/// </summary>
public sealed record RunnerRelease(Version Version, string Tag, bool IsTest, string Notes, Uri ZipUrl, long ZipSize, string? ZipSha256)
{
    /// <summary>"v1.5.0" or "v1.5.0 test build".</summary>
    public string Name => $"v{Version}{(IsTest ? " test build" : string.Empty)}";
}

/// <summary>A release to update to, and the commit its tag points at (what its exe was built from).</summary>
public sealed record UpdateOffer(RunnerRelease Release, string Commit)
{
    /// <summary>"v1.5.0 test build (1a2b3c4)".</summary>
    public string Name => $"{Release.Name} ({Commit[..7]})";
}

/// <summary>
/// The runner's own releases on GitHub, read without signing in (the repo is public). Only asked when the operator
/// presses Check for updates: GitHub allows 60 unsigned requests an hour, and a check takes two.
/// </summary>
public sealed partial class GitHubReleases(HttpClient http)
{
    public const string Repository = "constance012/Automated_GPU_Bench_Runner";
    private const string Api = $"https://api.github.com/repos/{Repository}";

    /// <summary>
    /// The newest build on GitHub when it isn't <paramref name="current"/>: a higher version, or the same version
    /// built from another commit. Null when <paramref name="current"/> is the newest.
    /// </summary>
    public async Task<UpdateOffer?> CheckAsync(BuildVersion current, bool includeTestBuilds, CancellationToken cancellationToken)
    {
        var release = await NewestAsync(includeTestBuilds, cancellationToken).ConfigureAwait(false)
                      ?? throw new UpdateException("GitHub lists no release with a runner zip.");
        if (release.Version < current.Version)
            return null;
        var commit = await CommitOfAsync(release.Tag, cancellationToken).ConfigureAwait(false);
        return IsNewer(current, release, commit) ? new UpdateOffer(release, commit) : null;
    }

    /// <summary>A build without a commit (made outside git) is only compared by version.</summary>
    internal static bool IsNewer(BuildVersion current, RunnerRelease release, string commit) =>
        release.Version > current.Version ||
        release.Version == current.Version && current.Commit is { } built && !built.Equals(commit, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The highest version with a runner zip. Without test builds that is GitHub's latest release, which is never a
    /// draft or pre-release.
    /// </summary>
    public async Task<RunnerRelease?> NewestAsync(bool includeTestBuilds, CancellationToken cancellationToken)
    {
        if (!includeTestBuilds)
        {
            using var latest = JsonDocument.Parse(await GetAsync($"{Api}/releases/latest", "application/vnd.github+json", cancellationToken).ConfigureAwait(false));
            return ParseRelease(latest.RootElement);
        }

        using var list = JsonDocument.Parse(await GetAsync($"{Api}/releases?per_page=30", "application/vnd.github+json", cancellationToken).ConfigureAwait(false));
        return Newest(list.RootElement.EnumerateArray().Select(ParseRelease).OfType<RunnerRelease>());
    }

    /// <summary>The highest version; the release itself before a test build of the same version left behind.</summary>
    internal static RunnerRelease? Newest(IEnumerable<RunnerRelease> releases) =>
        releases.OrderByDescending(r => r.Version).ThenBy(r => r.IsTest).FirstOrDefault();

    /// <summary>Null for a draft, a tag that is no version of the runner, or a release without its zip.</summary>
    internal static RunnerRelease? ParseRelease(JsonElement release)
    {
        if (release.GetProperty("draft").GetBoolean())
            return null;
        var tag = release.GetProperty("tag_name").GetString() ?? string.Empty;
        var match = TagPattern().Match(tag);
        if (!match.Success)
            return null;

        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (!ZipPattern().IsMatch(asset.GetProperty("name").GetString() ?? string.Empty))
                continue;
            const string prefix = "sha256:";
            var digest = asset.TryGetProperty("digest", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return new RunnerRelease(
                Version.Parse(match.Groups["version"].Value),
                tag,
                release.GetProperty("prerelease").GetBoolean(),
                release.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString()! : string.Empty,
                new Uri(asset.GetProperty("url").GetString()!),
                asset.GetProperty("size").GetInt64(),
                digest?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true ? digest[prefix.Length..] : null);
        }

        return null;
    }

    /// <summary>
    /// Downloads the release's zip to <paramref name="file"/> and checks it against the SHA-256 GitHub lists for it.
    /// A file that doesn't match, or a download that stops, is deleted. Progress is 0–1.
    /// </summary>
    public async Task DownloadAsync(RunnerRelease release, string file, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (release.ZipSha256 is not { } expected)
            throw new UpdateException($"GitHub lists no SHA-256 for {release.Name}'s zip, so the download could not be checked.");

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try
        {
            using var response = await SendAsync(release.ZipUrl.ToString(), "application/octet-stream", cancellationToken).ConfigureAwait(false);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var output = File.Create(file))
            {
                var buffer = new byte[1 << 18];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    sha.AppendData(buffer, 0, read);
                    done += read;
                    if (release.ZipSize > 0)
                        progress?.Report(Math.Min(1, done / (double)release.ZipSize));
                }
            }

            var actual = Convert.ToHexString(sha.GetHashAndReset());
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException($"The downloaded zip doesn't match the SHA-256 GitHub lists for {release.Name}; it was deleted. Try again.");
        }
        catch
        {
            File.Delete(file);
            throw;
        }
    }

    /// <summary>The commit a tag points at, whether the tag is annotated or not.</summary>
    private async Task<string> CommitOfAsync(string tag, CancellationToken cancellationToken)
    {
        var commit = (await GetAsync($"{Api}/commits/{Uri.EscapeDataString(tag)}", "application/vnd.github.sha", cancellationToken).ConfigureAwait(false)).Trim();
        return commit.Length == 40 && commit.All(Uri.IsHexDigit)
            ? commit
            : throw new UpdateException($"GitHub did not say which commit {tag} was built from.");
    }

    private async Task<string> GetAsync(string url, string accept, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(url, accept, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(string url, string accept, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("GpuBenchRunner", null)); // GitHub refuses requests without one
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return response;

        var status = response.StatusCode;
        response.Dispose();
        throw new UpdateException(status switch
        {
            HttpStatusCode.NotFound => "GitHub found no release (is the repo public?).",
            HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests => "GitHub refused the request: it allows 60 an hour from one address. Try again later.",
            _ => $"GitHub answered {(int)status} ({status}).",
        });
    }

    [GeneratedRegex(@"^v(?<version>\d+\.\d+\.\d+)(-test)?$")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"^GpuBenchRunner-v\d+\.\d+\.\d+-win-x64\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex ZipPattern();
}
