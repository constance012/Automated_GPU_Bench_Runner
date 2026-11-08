namespace GpuBenchRunner.Upload;

/// <summary>
/// Puts a local file into a cloud folder. The first implementation drives the TeraBox web UI with
/// Playwright (milestone M3); an API or desktop-client uploader can replace it without touching the steps.
/// </summary>
public interface IUploader
{
    string Name { get; }

    /// <summary>Uploads <paramref name="localFile"/> into <paramref name="cloudFolder"/> (e.g. "/GPU Bench/FurMark").</summary>
    Task<UploadResult> UploadAsync(string localFile, string cloudFolder, CancellationToken cancellationToken);
}

public sealed record UploadResult(bool Success, string LocalFile, string CloudFolder, string? Error = null);
