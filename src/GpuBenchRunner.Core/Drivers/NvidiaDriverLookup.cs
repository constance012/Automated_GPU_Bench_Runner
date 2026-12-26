using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>A GPU in NVIDIA's driver lookup: its series (<c>psid</c>) and product (<c>pfid</c>) IDs.</summary>
public sealed record NvidiaProduct(string Name, int SeriesId, int ProductId);

/// <summary>A driver NVIDIA's lookup offers: release number, direct link and what kind it is.</summary>
public sealed record NvidiaDriver(string Version, string Name, DateOnly? Released, Uri DownloadUrl, long? SizeBytes, bool Whql, int OsId)
{
    public bool ForWindows8 => OsId == NvidiaDriverLookup.Windows8x64;

    public string SizeText => SizeBytes is { } b ? $"{b / 1024d / 1024d:0} MB" : "unknown size";
}

/// <summary>
/// NVIDIA's public driver lookups (no sign-in). By device ID (<see cref="LatestForDeviceAsync"/>, checked on 2026-12-26):
/// what the runner asks first. By name (checked on 2026-12-19): the product list gives a GPU's series and product IDs,
/// the lookup the newest driver for them. Both give a direct link on us.download.nvidia.com. The newest WHQL driver
/// comes first (DCH, then standard: Fermi and older have no DCH driver); when none is WHQL, the newest for Windows 10
/// 64-bit, then for Windows 8 64-bit (the GeForce 6 and 7 series' 309.08). Quadro cards get NVIDIA's driver for
/// professional cards, which is what the lookup answers for them.
/// </summary>
public sealed class NvidiaDriverLookup(HttpClient http)
{
    public const int Windows10x64 = 57;
    public const int Windows8x64 = 28;
    private const string ProductListUrl = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3";

    /// <summary>The lookups tried in order: (OS, WHQL, DCH).</summary>
    internal static readonly (int Os, bool Whql, bool Dch)[] Attempts =
    [
        (Windows10x64, true, true),
        (Windows10x64, true, false),
        (Windows10x64, false, true),
        (Windows10x64, false, false),
        (Windows8x64, true, false),
        (Windows8x64, false, false),
    ];

    private const string DeviceLookupUrl =
        "https://gfwsl.geforce.com/nvidia_web_services/controller.gfeclientcontent.NG.php/com.nvidia.services.GFEClientContent_NG.getDispDrvrByDevid/";

    /// <summary>The lookups by device ID tried in order: (OS, its version, its build, DCH).</summary>
    internal static readonly (int Os, string Version, string Build, bool Dch)[] DeviceAttempts =
    [
        (Windows10x64, "10.0", "19045", true),
        (Windows10x64, "10.0", "19045", false),
        (Windows8x64, "6.2", "9200", false),
    ];

    private IReadOnlyList<NvidiaProduct>? _products;

    /// <summary>
    /// The newest driver for a card by its PCI device ID, which a card keeps without a driver, when Windows and GPU-Z
    /// only know it as "Microsoft Basic Display Adapter". Same rule as by name: WHQL first, then any for Windows 10,
    /// then Windows 8. Null when NVIDIA offers none for the ID.
    /// </summary>
    public async Task<NvidiaDriver?> LatestForDeviceAsync(string hardwareId, CancellationToken cancellationToken)
    {
        if (HardwareIds.VendorOf(hardwareId) != DriverVendor.Nvidia)
            return null;

        NvidiaDriver? notWhql = null;
        foreach (var (os, version, build, dch) in DeviceAttempts)
        {
            if (os == Windows8x64 && notWhql is not null)
                break;
            using var response = await http.SendAsync(Request(new Uri(DeviceUrl(hardwareId, version, build, dch))), cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                continue; // 404: no driver for this ID on this Windows
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (ParseDeviceLookup(json, os) is not { } driver)
                continue;
            if (driver.Whql)
                return await WithSizeAsync(driver, cancellationToken).ConfigureAwait(false);
            notWhql ??= driver;
        }

        return notWhql is null ? null : await WithSizeAsync(notWhql, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The device lookup gives no file size; the download server does.</summary>
    private async Task<NvidiaDriver> WithSizeAsync(NvidiaDriver driver, CancellationToken cancellationToken)
    {
        try
        {
            using var request = Request(driver.DownloadUrl);
            request.Method = HttpMethod.Head;
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode && response.Content.Headers.ContentLength is > 0 and var size ? driver with { SizeBytes = size } : driver;
        }
        catch (HttpRequestException)
        {
            return driver; // only the size shown is missing
        }
    }

    internal static string DeviceUrl(string hardwareId, string osVersion, string osBuild, bool dch)
    {
        var device = HardwareIds.Normalize(hardwareId)![^4..];
        var query = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["dIDa"] = new[] { $"{device}_{HardwareIds.NvidiaVendorId}" },
            ["osC"] = osVersion,
            ["osB"] = osBuild,
            ["is6"] = "1",
            ["lg"] = "1033",
            ["iLp"] = "0",
            ["prvMd"] = "0",
            ["gcV"] = "3.27.0.112",
            ["gIsB"] = "0",
            ["dch"] = dch ? "1" : "0",
            ["upCRD"] = "0",
            ["isCRD"] = "0",
        });
        return DeviceLookupUrl + Uri.EscapeDataString(query);
    }

    /// <summary>The device lookup's answer (<c>DriverAttributes</c>), or null when it offers nothing.</summary>
    internal static NvidiaDriver? ParseDeviceLookup(string json, int os)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("DriverAttributes", out var info) || info.ValueKind != JsonValueKind.Object)
                return null;

            var version = Text("Version");
            if (string.IsNullOrWhiteSpace(version) || DownloadUri(Text("DownloadURLAdmin")) is not { } uri)
                return null;
            var released = Text("ReleaseDateTime") is { Length: >= 10 } date &&
                           DateOnly.TryParseExact(date[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateOnly?)null;
            return new NvidiaDriver(version, Uri.UnescapeDataString(Text("Name") ?? string.Empty), released, uri, null, Text("IsWHQL") == "1", os);

            string? Text(string name) => info.TryGetProperty(name, out var value)
                ? value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), _ => null }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The download link over https (older entries still say http://), or null when it is none.</summary>
    private static Uri? DownloadUri(string? url) =>
        !Uri.TryCreate(url, UriKind.Absolute, out var uri) ? null
        : uri.Scheme == Uri.UriSchemeHttp ? new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri
        : uri;

    public async Task<IReadOnlyList<NvidiaProduct>> ProductsAsync(CancellationToken cancellationToken)
    {
        if (_products is null)
            _products = ParseProducts(await GetStringAsync(ProductListUrl, cancellationToken).ConfigureAwait(false));
        return _products;
    }

    /// <summary>The card's product in NVIDIA's list, from GPU-Z's or Windows' name for it; null when it isn't listed.</summary>
    public async Task<NvidiaProduct?> FindProductAsync(string cardName, CancellationToken cancellationToken) =>
        Match(await ProductsAsync(cancellationToken).ConfigureAwait(false), cardName);

    /// <summary>The newest driver for the product by the rule above, or null when NVIDIA offers none.</summary>
    public async Task<NvidiaDriver?> LatestAsync(NvidiaProduct product, CancellationToken cancellationToken)
    {
        foreach (var (os, whql, dch) in Attempts)
        {
            var json = await GetStringAsync(LookupUrl(product, os, whql, dch), cancellationToken).ConfigureAwait(false);
            if (ParseLookup(json, os) is { } driver)
                return driver;
        }

        return null;
    }

    /// <summary>Downloads to <paramref name="file"/> (via a .part file); progress is 0–1.</summary>
    public async Task DownloadAsync(Uri url, string file, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var part = file + ".part";
        using (var response = await http.SendAsync(Request(url), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var output = File.Create(part);
            var buffer = new byte[1 << 20];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                done += read;
                if (total is > 0)
                    progress?.Report(done / (double)total.Value);
            }

            if (total is { } expected && done != expected)
                throw new IOException($"The download stopped at {done} of {expected} bytes.");
        }

        File.Move(part, file, overwrite: true);
    }

    internal static string LookupUrl(NvidiaProduct product, int os, bool whql, bool dch) =>
        "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php" +
        $"?func=DriverManualLookup&psid={product.SeriesId}&pfid={product.ProductId}&osID={os}&languageCode=1033" +
        $"&isWHQL={(whql ? 1 : 0)}&dch={(dch ? 1 : 0)}&sort1=0&numberOfResults=1";

    internal static IReadOnlyList<NvidiaProduct> ParseProducts(string xml) =>
        XDocument.Parse(xml).Descendants("LookupValue")
            .Select(v => (Name: (string?)v.Element("Name"), Series: (string?)v.Attribute("ParentID"), Product: (string?)v.Element("Value")))
            .Where(v => v.Name is not null &&
                        int.TryParse(v.Series, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) &&
                        int.TryParse(v.Product, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            .Select(v => new NvidiaProduct(v.Name!.Trim(), int.Parse(v.Series!, CultureInfo.InvariantCulture), int.Parse(v.Product!, CultureInfo.InvariantCulture)))
            .ToList();

    /// <summary>
    /// GPU-Z's name ("NVIDIA GeForce GTX 1080 Ti") against the list's ("GeForce GTX 1080 Ti", sometimes with the
    /// "NVIDIA"): equal ignoring case and that word; laptop GPUs only for a laptop name.
    /// </summary>
    internal static NvidiaProduct? Match(IReadOnlyList<NvidiaProduct> products, string cardName)
    {
        var wanted = Normalize(cardName);
        if (wanted.Length == 0)
            return null;
        var laptop = IsLaptop(cardName);
        var candidates = products.Where(p => IsLaptop(p.Name) == laptop).ToList();
        return candidates.FirstOrDefault(p => Normalize(p.Name) == wanted)
               ?? candidates.FirstOrDefault(p => Normalize(p.Name).EndsWith(" " + wanted, StringComparison.Ordinal))
               ?? candidates.FirstOrDefault(p => wanted.EndsWith(" " + Normalize(p.Name), StringComparison.Ordinal));
    }

    private static bool IsLaptop(string name) =>
        name.Contains("Laptop", StringComparison.OrdinalIgnoreCase) || name.Contains("Notebook", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Max-Q", StringComparison.OrdinalIgnoreCase) || name.Contains("Mobile", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith("M", StringComparison.Ordinal) && name.Contains("GTX", StringComparison.Ordinal);

    private static string Normalize(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => !w.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase));
        return string.Join(' ', words).ToUpperInvariant();
    }

    /// <summary>The lookup's answer (<c>IDS[0].downloadInfo</c>), or null when it offers nothing.</summary>
    internal static NvidiaDriver? ParseLookup(string json, int os)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("IDS", out var ids) || ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0)
                return null;
            if (!ids[0].TryGetProperty("downloadInfo", out var info))
                return null;

            var version = Text(info, "Version");
            if (string.IsNullOrWhiteSpace(version) || DownloadUri(Text(info, "DownloadURL")) is not { } uri)
                return null;

            return new NvidiaDriver(
                version,
                Uri.UnescapeDataString(Text(info, "Name") ?? string.Empty),
                DateOnly.TryParseExact(Text(info, "ReleaseDateTime"), "ddd MMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
                uri,
                ParseSize(Text(info, "DownloadURLFileSize")),
                Text(info, "IsWHQL") == "1",
                os);
        }
        catch (JsonException)
        {
            return null;
        }

        static string? Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>"912.74 MB" or "1.04 GB" → bytes.</summary>
    internal static long? ParseSize(string? text)
    {
        var parts = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return null;
        return parts[1].ToUpperInvariant() switch
        {
            "KB" => (long)(value * 1024),
            "MB" => (long)(value * 1024 * 1024),
            "GB" => (long)(value * 1024 * 1024 * 1024),
            _ => null,
        };
    }

    private async Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await http.SendAsync(Request(new Uri(url)), cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private static HttpRequestMessage Request(Uri url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("GpuBenchRunner");
        return request;
    }
}
