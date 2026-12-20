namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// Adds a driver package to the cache, from an installer (NVIDIA's download, or one the operator downloaded) or an
/// unpacked folder: unpacks or copies it, reads its display <c>.inf</c> files for the vendor, version and cards, leaves
/// the extras out (<see cref="PackageTrim"/>) and moves it to its folder. Done before any restart, since Safe Mode has
/// no network.
/// </summary>
public static class DriverImport
{
    private const string IncomingFolder = ".incoming";

    /// <summary>
    /// Adds <paramref name="source"/> (an installer or a folder) to the cache. <c>Added</c> is false when the same
    /// version was cached already; <c>Pruned</c> are the older packages the new one made redundant.
    /// </summary>
    public static async Task<(DriverPackage Package, bool Added, IReadOnlyList<DriverPackage> Pruned)> AddAsync(
        DriverCache cache,
        string source,
        bool forWindows8,
        Action<string>? log,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var incoming = Path.Combine(cache.Folder, IncomingFolder, Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Task.Run(() =>
            {
                if (Directory.Exists(source))
                {
                    log?.Invoke($"Copying {source} into the driver cache.");
                    CopyFolder(source, incoming, cancellationToken);
                }
                else
                {
                    log?.Invoke($"Unpacking {Path.GetFileName(source)}.");
                    PackageUnpacker.Unpack(source, incoming, progress, cancellationToken);
                }
            }, cancellationToken).ConfigureAwait(false);

            var root = PackageRoot(incoming);
            var infs = await Task.Run(() => DisplayInfs(root), cancellationToken).ConfigureAwait(false);
            if (infs.Count == 0)
            {
                throw new DriverPackageException(
                    $"{Path.GetFileName(source)} holds no display driver .inf file: not a driver package (a web installer only downloads one).");
            }

            // A folder above several unpacked packages (C:\AMD with two drivers in it) would mix their cards.
            if (infs.Select(i => i.Version).Where(v => v is not null).Distinct().Count() > 1)
            {
                throw new DriverPackageException(
                    $"{Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar))} holds several driver versions; choose one package's own folder (the one holding its Setup.exe).");
            }

            var ids = infs.SelectMany(i => i.HardwareIds).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var vendor = ids.GroupBy(HardwareIds.VendorOf).Where(g => g.Key is not null).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault()
                         ?? throw new DriverPackageException($"{Path.GetFileName(source)} is neither an NVIDIA nor an AMD display driver.");
            var version = infs.Select(i => i.Version).Where(v => v is not null).Max()
                          ?? throw new DriverPackageException($"{Path.GetFileName(source)}: its display .inf has no DriverVer.");
            var date = infs.Where(i => i.Version == version).Select(i => i.Date).FirstOrDefault();
            var display = DriverVersions.Display(vendor, version);

            if (cache.Find(vendor, display) is { } existing)
            {
                log?.Invoke($"{existing.Describe()} is already in the driver cache.");
                return (existing, false, []);
            }

            var removed = PackageTrim.Apply(vendor, root);
            var id = Path.Combine(vendor == DriverVendor.Nvidia ? "nvidia" : "amd", SafeName(display));
            var final = Path.Combine(cache.Folder, id);
            DriverCache.TryDeleteFolder(final);
            Directory.CreateDirectory(Path.GetDirectoryName(final)!);
            Directory.Move(root, final);

            var package = new DriverPackage
            {
                Id = id,
                Vendor = vendor,
                Version = version.ToString(),
                DisplayVersion = display,
                Date = date,
                Source = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar)),
                AddedUtc = DateTime.UtcNow,
                Installer = FindInstaller(final) is { } installer ? Path.GetRelativePath(final, installer) : string.Empty,
                ForWindows8 = forWindows8,
                Removed = removed,
                HardwareIds = ids,
            };
            var pruned = cache.Add(package);
            return (package, true, pruned);
        }
        finally
        {
            DriverCache.TryDeleteFolder(incoming);
        }
    }

    /// <summary>The display <c>.inf</c> files of an unpacked package that list NVIDIA or AMD cards.</summary>
    internal static IReadOnlyList<InfInfo> DisplayInfs(string root) =>
        Directory.EnumerateFiles(root, "*.inf", SearchOption.AllDirectories)
            .Select(InfFile.Read)
            .Where(i => i.IsDisplay && i.HardwareIds.Any(id => HardwareIds.VendorOf(id) is not null))
            .ToList();

    /// <summary>The package's top folder: past a lone wrapper folder (an AMD folder added one level up, a zip with one folder).</summary>
    internal static string PackageRoot(string folder)
    {
        var root = folder;
        while (!Directory.EnumerateFiles(root).Any() && Directory.GetDirectories(root) is [var only])
            root = only;
        return root;
    }

    /// <summary>The shallowest <c>setup.exe</c> (NVIDIA's, AMD's), or null.</summary>
    internal static string? FindInstaller(string root) =>
        Directory.EnumerateFiles(root, "setup.exe", new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive, MaxRecursionDepth = 3 })
            .OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
            .FirstOrDefault();

    private static string SafeName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static void CopyFolder(string source, string target, CancellationToken cancellationToken)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path, overwrite: true);
        }
    }
}
