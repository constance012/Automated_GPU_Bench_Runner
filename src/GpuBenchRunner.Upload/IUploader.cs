namespace GpuBenchRunner.Upload;

/// <summary>
/// Puts a local file into a cloud folder. Unused for now: the TeraBox desktop client's folder backup
/// uploads the PNGs. Kept as the seam for a direct uploader (API or web) if one is ever needed.
/// </summary>
public interface IUploader
{
    string Name { get; }

    /// <summary>Uploads <paramref name="localFile"/> into <paramref name="cloudFolder"/> (e.g. "/GPU Bench/FurMark").</summary>
    Task<UploadResult> UploadAsync(string localFile, string cloudFolder, CancellationToken cancellationToken);
}

public sealed record UploadResult(bool Success, string LocalFile, string CloudFolder, string? Error = null);
