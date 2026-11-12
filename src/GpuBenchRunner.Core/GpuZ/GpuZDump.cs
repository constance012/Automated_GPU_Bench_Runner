using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GpuBenchRunner.Core.GpuZ;

/// <summary>
/// PCIe lane widths from GPU-Z's bus interface, e.g. "PCIe x16 3.0 @ x8 1.1" → supported x16, current x8. The PCIe
/// version is ignored on purpose: cards drop to a lower version at idle to save power and go back up under load.
/// </summary>
public sealed partial record PcieLink(int SupportedWidth, int CurrentWidth)
{
    /// <summary>True when the card runs on fewer lanes than it supports (x16 card in an x8 slot or riser).</summary>
    public bool IsNarrowed => CurrentWidth < SupportedWidth;

    /// <summary>The form's suffix for a narrowed link, e.g. "x8".</summary>
    public string Suffix => $"x{CurrentWidth}";

    [GeneratedRegex(@"x(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex WidthRegex();

    [GeneratedRegex(@"^x\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex WidthOnlyRegex();

    /// <summary>
    /// The form's suffix after a detection. A narrowed link sets "x8" when the suffix is empty or only an earlier
    /// width; any other text you typed is kept and the width is added ("OC" → "OC x8"). A full-width link removes a
    /// width the detection had put there before (<paramref name="previousAuto"/>), and leaves typed text alone.
    /// </summary>
    public static string ApplyToSuffix(string? currentSuffix, PcieLink? link, string? previousAuto)
    {
        var current = currentSuffix?.Trim() ?? string.Empty;

        if (link is not { IsNarrowed: true })
            return previousAuto is not null && current.Equals(previousAuto, StringComparison.OrdinalIgnoreCase) ? string.Empty : current;

        if (current.Length == 0 || WidthOnlyRegex().IsMatch(current))
            return link.Suffix;

        var words = current.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Contains(link.Suffix, StringComparer.OrdinalIgnoreCase) ? current : $"{current} {link.Suffix}";
    }

    /// <summary>Reads "PCIe x16 3.0 @ x8 3.0"; returns null for anything else (AGP, PCI, empty).</summary>
    public static PcieLink? Parse(string? busInterface)
    {
        if (string.IsNullOrWhiteSpace(busInterface) ||
            !busInterface.TrimStart().StartsWith("PCIe", StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = busInterface.Split('@', 2);
        if (parts.Length != 2)
            return null;

        var supported = WidthRegex().Match(parts[0]);
        var current = WidthRegex().Match(parts[1]);
        if (!supported.Success || !current.Success ||
            !int.TryParse(supported.Groups[1].Value, CultureInfo.InvariantCulture, out var supportedWidth) ||
            !int.TryParse(current.Groups[1].Value, CultureInfo.InvariantCulture, out var currentWidth))
            return null;

        return new PcieLink(supportedWidth, currentWidth);
    }
}

/// <summary>One <c>&lt;card&gt;</c> from a GPU-Z <c>-dump</c> file.</summary>
public sealed record GpuZCard(
    string Name,
    string Vendor,
    string VendorId,
    string MemoryType,
    int MemorySizeMb,
    string Location,
    string BusInterface = "")
{
    /// <summary>The PCIe link widths, or null when GPU-Z reports no PCIe bus interface.</summary>
    public PcieLink? PcieLink => PcieLink.Parse(BusInterface);

    /// <summary>
    /// Integrated GPUs share system memory (DDR, "System Shared"); discrete cards have their own GDDR or HBM.
    /// This also keeps Intel Arc cards (GDDR6) discrete.
    /// </summary>
    public bool IsIntegrated =>
        !(MemoryType.Contains("GDDR", StringComparison.OrdinalIgnoreCase) ||
          MemoryType.Contains("HBM", StringComparison.OrdinalIgnoreCase));

    /// <summary>"11 GB" for 11264 MB, "512 MB" below 1 GB.</summary>
    public string MemorySizeText => MemorySizeMb >= 1024
        ? (MemorySizeMb / 1024.0).ToString(MemorySizeMb % 1024 == 0 ? "0" : "0.#", CultureInfo.InvariantCulture) + " GB"
        : MemorySizeMb + " MB";
}

/// <summary>Reads GPU-Z's <c>-dump file.xml</c> output, used to pre-fill the job form.</summary>
public static class GpuZDump
{
    private static readonly string[] VendorWords = ["NVIDIA", "GeForce", "AMD", "ATI", "Radeon", "Intel"];

    public static IReadOnlyList<GpuZCard> Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        if (doc.Root?.Name.LocalName != "gpuz_dump")
            throw new FormatException("Not a GPU-Z dump: the root element is not <gpuz_dump>.");

        return doc.Root.Elements("card").Select(card => new GpuZCard(
            Name: Text(card, "cardname"),
            Vendor: Text(card, "vendor"),
            VendorId: Text(card, "vendorid"),
            MemoryType: Text(card, "memtype"),
            MemorySizeMb: int.TryParse(Text(card, "memsize"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mb) ? mb : 0,
            Location: Text(card, "location"),
            BusInterface: Text(card, "businterface"))).ToList();
    }

    public static IReadOnlyList<GpuZCard> Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>The discrete card to test: the first one that is not integrated, or the first card if all are.</summary>
    public static GpuZCard? PickDiscrete(IReadOnlyList<GpuZCard> cards) =>
        cards.FirstOrDefault(c => !c.IsIntegrated) ?? cards.FirstOrDefault();

    /// <summary>
    /// Suggests the form's model from GPU-Z's card name by dropping vendor words:
    /// "NVIDIA GeForce GTX 1080 Ti" → "GTX 1080 Ti", "AMD Radeon RX 580" → "RX 580".
    /// </summary>
    public static string SuggestModel(string cardName)
    {
        var words = cardName.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && VendorWords.Contains(words[0], StringComparer.OrdinalIgnoreCase))
            words.RemoveAt(0);
        return string.Join(' ', words);
    }

    /// <summary>Runs <c>GPU-Z.exe -dump &lt;path&gt;</c> and parses the result. GPU-Z needs admin rights.</summary>
    public static async Task<IReadOnlyList<GpuZCard>> RunAsync(
        string gpuZExePath,
        string dumpPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (File.Exists(dumpPath))
            File.Delete(dumpPath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dumpPath))!);

        using var process = Process.Start(new ProcessStartInfo(gpuZExePath)
        {
            ArgumentList = { "-dump", dumpPath },
            WorkingDirectory = Path.GetDirectoryName(gpuZExePath) ?? string.Empty,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException($"Could not start {gpuZExePath}.");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"GPU-Z did not finish the dump within {timeout.TotalSeconds:0} s.");
        }

        if (!File.Exists(dumpPath))
            throw new FileNotFoundException($"GPU-Z exited (code {process.ExitCode}) without writing {dumpPath}.", dumpPath);

        return Load(dumpPath);
    }

    private static string Text(XElement card, string name) => card.Element(name)?.Value.Trim() ?? string.Empty;
}
