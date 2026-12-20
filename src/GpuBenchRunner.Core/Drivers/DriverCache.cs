using System.Text.Json;
using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>A cached package made redundant by a newer one that installs for all its cards.</summary>
public sealed record Supersession(DriverPackage Old, DriverPackage By);

/// <summary>The newest driver NVIDIA's lookup offered for a card, kept so Start can warn without going online.</summary>
public sealed record KnownDriver(string DisplayVersion, DateTime CheckedUtc);

/// <summary>
/// The driver cache (v1.4.0): unpacked packages in a folder of their own each (<c>nvidia\582.78</c>), indexed in
/// <c>drivers.json</c> by the hardware IDs their display <c>.inf</c> files list. A card's driver is the newest package
/// that lists its ID. A package is deleted only once a newer one of the same vendor lists every ID it lists, so an
/// older package stays while it is still the newest for some card.
/// </summary>
public sealed class DriverCache
{
    public const string IndexFileName = "drivers.json";

    private sealed class Index
    {
        public List<DriverPackage> Packages { get; set; } = [];
        public Dictionary<string, KnownDriver> Latest { get; set; } = [];
    }

    private readonly Index _index;

    private DriverCache(string folder, Index index)
    {
        Folder = folder;
        _index = index;
    }

    public string Folder { get; }

    public IReadOnlyList<DriverPackage> Packages => _index.Packages;

    /// <summary>The cache in <paramref name="folder"/>; packages whose folder is gone are dropped from the index.</summary>
    public static DriverCache Load(string folder)
    {
        var path = Path.Combine(folder, IndexFileName);
        Index index;
        try
        {
            index = File.Exists(path)
                ? JsonSerializer.Deserialize<Index>(File.ReadAllText(path), ConfigLoader.JsonOptions) ?? new Index()
                : new Index();
        }
        catch (JsonException)
        {
            index = new Index();
        }

        index.Packages.RemoveAll(p => !Directory.Exists(Path.Combine(folder, p.Id)));
        index.Latest = new Dictionary<string, KnownDriver>(index.Latest, StringComparer.Ordinal);
        var cache = new DriverCache(folder, index);
        cache.RereadOldCardLists();
        return cache;
    }

    /// <summary>Packages added before the card lists came from the models sections only get their list read again, once.</summary>
    private void RereadOldCardLists()
    {
        var changed = false;
        for (var i = 0; i < _index.Packages.Count; i++)
        {
            var package = _index.Packages[i];
            if (package.CardListFormat >= DriverPackage.CurrentCardListFormat)
                continue;
            try
            {
                var ids = DriverImport.DisplayInfs(PathOf(package)).SelectMany(inf => inf.HardwareIds)
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                _index.Packages[i] = package with { HardwareIds = ids, CardListFormat = DriverPackage.CurrentCardListFormat };
                changed = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Read again next time.
            }
        }

        if (changed)
        {
            try
            {
                Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Kept in memory; saved with the next change.
            }
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, IndexFileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_index, ConfigLoader.JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    public string PathOf(DriverPackage package) => Path.Combine(Folder, package.Id);

    /// <summary>The newest cached package that lists the card's hardware ID, or null.</summary>
    public DriverPackage? Find(string hardwareId) =>
        _index.Packages.Where(p => p.Supports(hardwareId)).MaxBy(p => p.ParsedVersion);

    public DriverPackage? Find(DriverVendor vendor, string displayVersion) =>
        _index.Packages.FirstOrDefault(p => p.Vendor == vendor && p.DisplayVersion == displayVersion);

    /// <summary>What NVIDIA's lookup last offered for the card, if it was asked.</summary>
    public KnownDriver? LatestKnown(string hardwareId) =>
        HardwareIds.Normalize(hardwareId) is { } id && _index.Latest.TryGetValue(id, out var known) ? known : null;

    public void RememberLatest(string hardwareId, string displayVersion)
    {
        if (HardwareIds.Normalize(hardwareId) is { } id)
            _index.Latest[id] = new KnownDriver(displayVersion, DateTime.UtcNow);
    }

    /// <summary>
    /// The newest driver version known for the card: the newest cached package that supports it, or what NVIDIA's lookup
    /// last offered when that is newer. Null when nothing is known.
    /// </summary>
    public string? NewestKnown(string hardwareId)
    {
        var cached = Find(hardwareId)?.DisplayVersion;
        var looked = LatestKnown(hardwareId)?.DisplayVersion;
        if (cached is null)
            return looked;
        if (looked is null)
            return cached;
        return DriverVersions.CompareRelease(looked, cached) > 0 ? looked : cached;
    }

    /// <summary>
    /// Adds an unpacked package already moved to its folder (<see cref="DriverPackage.Id"/>) and deletes the older packages
    /// it makes redundant. The package being added is never deleted, even when a newer cached one covers all its cards
    /// (the operator added it on purpose).
    /// </summary>
    public IReadOnlyList<Supersession> Add(DriverPackage package)
    {
        package = package with { CardListFormat = DriverPackage.CurrentCardListFormat };
        _index.Packages.RemoveAll(p => p.Id.Equals(package.Id, StringComparison.OrdinalIgnoreCase));
        _index.Packages.Add(package);
        var removed = Superseded(_index.Packages).Where(s => s.Old.Id != package.Id).ToList();
        foreach (var (old, _) in removed)
        {
            _index.Packages.Remove(old);
            TryDeleteFolder(PathOf(old));
        }

        Save();
        return removed;
    }

    /// <summary>
    /// The packages a newer package of the same vendor makes redundant (one that installs for every card they install
    /// for), each with that newer package.
    /// </summary>
    internal static IReadOnlyList<Supersession> Superseded(IReadOnlyList<DriverPackage> packages) =>
        packages
            .Select(p => new Supersession(p, packages
                .Where(newer =>
                    !ReferenceEquals(newer, p) &&
                    newer.Vendor == p.Vendor &&
                    newer.ParsedVersion > p.ParsedVersion &&
                    p.HardwareIds.Count > 0 &&
                    p.HardwareIds.All(id => newer.HardwareIds.Contains(id, StringComparer.Ordinal)))
                .MaxBy(newer => newer.ParsedVersion)!))
            .Where(s => s.By is not null)
            .ToList();

    public static void TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next clean-up; the index no longer lists it.
        }
    }
}
