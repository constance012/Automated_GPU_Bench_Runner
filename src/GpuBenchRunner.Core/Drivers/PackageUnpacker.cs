using System.IO.Compression;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// Unpacks a driver installer without running it: NVIDIA's are a 7-Zip archive behind a small self-extractor (checked
/// on 342.01 and 582.78), as are many AMD ones; a zip behind a stub works too. Anything else is refused with a hint to
/// let the installer unpack itself and add that folder instead.
/// </summary>
public static class PackageUnpacker
{
    private static readonly byte[] SevenZipSignature = [(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C];

    /// <summary>Unpacks <paramref name="installer"/> into <paramref name="target"/>; progress is 0–1 by entry count.</summary>
    public static void Unpack(string installer, string target, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(target);
        if (TryUnpackSevenZip(installer, target, progress, cancellationToken) || TryUnpackZip(installer, target, progress, cancellationToken))
            return;

        throw new DriverPackageException(
            $"{Path.GetFileName(installer)} can't be unpacked here. Run it once so it unpacks itself (AMD's installers unpack to C:\\AMD), " +
            "cancel the installation, then add that folder with Add package… → Unpacked folder….");
    }

    private static bool TryUnpackSevenZip(string installer, string target, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        foreach (var offset in FindSignatures(installer, SevenZipSignature, maxHits: 8))
        {
            using var file = File.OpenRead(installer);
            IArchive archive;
            int count;
            try
            {
                archive = ArchiveFactory.OpenArchive(new OffsetStream(file, offset), new ReaderOptions());
                if (archive.Type != ArchiveType.SevenZip)
                {
                    archive.Dispose();
                    continue;
                }

                count = archive.Entries.Count(e => !e.IsDirectory);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue; // the bytes happened to match inside the self-extractor; try the next match
            }

            using (archive)
            {
                if (count == 0)
                    continue;

                var done = 0;
                using var reader = archive.ExtractAllEntries();
                while (reader.MoveToNextEntry())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (reader.Entry.IsDirectory || reader.Entry.Key is not { } key)
                        continue;
                    var path = SafePath(target, key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using (var output = File.Create(path))
                        reader.WriteEntryTo(output);
                    progress?.Report(++done / (double)count);
                }
            }

            return true;
        }

        return false;
    }

    private static bool TryUnpackZip(string installer, string target, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(installer);
            _ = zip.Entries.Count;
        }
        catch (InvalidDataException)
        {
            return false;
        }

        using (zip)
        {
            var files = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
            for (var i = 0; i < files.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = SafePath(target, files[i].FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                files[i].ExtractToFile(path, overwrite: true);
                progress?.Report((i + 1) / (double)files.Count);
            }
        }

        return true;
    }

    /// <summary>The entry's path under <paramref name="target"/>; an entry that would land outside it is refused.</summary>
    internal static string SafePath(string target, string entry)
    {
        var root = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, entry.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new DriverPackageException($"The package holds a file outside its folder ({entry}); not unpacked.");
        return path;
    }

    /// <summary>Where <paramref name="signature"/> starts in the file, first match first.</summary>
    internal static IEnumerable<long> FindSignatures(string path, byte[] signature, int maxHits)
    {
        using var file = File.OpenRead(path);
        var buffer = new byte[1 << 20];
        long position = 0;
        var hits = 0;
        while (true)
        {
            file.Position = position;
            var read = file.Read(buffer, 0, buffer.Length);
            if (read < signature.Length)
                yield break;

            for (var i = 0; i + signature.Length <= read; i++)
            {
                if (buffer[i] != signature[0] || !buffer.AsSpan(i, signature.Length).SequenceEqual(signature))
                    continue;
                yield return position + i;
                if (++hits >= maxHits)
                    yield break;
            }

            if (read < buffer.Length)
                yield break;
            position += read - signature.Length + 1;
        }
    }

    /// <summary>A read-only view of a stream from an offset on, so the archive reader sees the archive at position 0.</summary>
    private sealed class OffsetStream(Stream inner, long start) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length - start;

        public override long Position
        {
            get => inner.Position - start;
            set => inner.Position = value + start;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (inner.Position < start)
                inner.Position = start;
            return inner.Read(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin) => origin switch
        {
            SeekOrigin.Begin => inner.Seek(offset + start, SeekOrigin.Begin) - start,
            SeekOrigin.Current => inner.Seek(offset, SeekOrigin.Current) - start,
            _ => inner.Seek(offset, SeekOrigin.End) - start,
        };

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>A driver package that can't be added or used; the message says why, for the console.</summary>
public sealed class DriverPackageException(string message, Exception? inner = null) : Exception(message, inner);
