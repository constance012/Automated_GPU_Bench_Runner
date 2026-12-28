namespace GpuBenchRunner.Core.GpuZ;

/// <summary>
/// The check before a job starts (v1.3.1): does GPU-Z's detected card match the form, and does it run on all its PCIe
/// lanes? Each problem is a reason the form asks about (Start anyway or cancel) in one question.
/// </summary>
public static class CardCheck
{
    /// <summary>Words that say who made the GPU, not which GPU it is; dropped before comparing.</summary>
    private static readonly HashSet<string> VendorWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "nvidia", "geforce", "amd", "ati", "radeon", "intel", "arc", "graphics",
    };

    /// <summary>
    /// The reasons to ask before starting: the detected GPU and <paramref name="model"/> differ (a card loaded under
    /// the wrong Card ID), or the card runs on fewer PCIe lanes than it supports (badly seated, or a damaged slot or
    /// edge connector). Empty when there is nothing to ask, or no detection to compare with.
    /// </summary>
    public static IReadOnlyList<string> Reasons(GpuZCard? detected, string model)
    {
        if (detected is null)
            return [];

        var reasons = new List<string>();
        if (detected.HasNoDriver)
            reasons.Add("The card has no driver (Windows runs it on its basic display driver): install one on the Driver tab first.");
        else if (!string.IsNullOrWhiteSpace(model) && !SameModel(detected.Name, model))
            reasons.Add($"GPU-Z detected {GpuZDump.SuggestModel(detected.Name)} ({detected.Name}), but the Model is {model.Trim()}.");
        if (detected.PcieLink is { IsNarrowed: true } link)
        {
            reasons.Add($"The card runs on PCIe x{link.CurrentWidth} of the x{link.SupportedWidth} it supports: it may be badly " +
                        "seated, or its slot or edge connector damaged.");
        }

        return reasons;
    }

    /// <summary>
    /// True when both name the same GPU: compared word by word ignoring case, punctuation, spacing, vendor words
    /// (GeForce, Radeon) and memory sizes ("4GB"), so "NVIDIA GeForce GTX 1080 Ti" matches "GTX 1080Ti" but not
    /// "GTX 1080", and "HD 6800 Series" doesn't match "HD 6870".
    /// </summary>
    public static bool SameModel(string detected, string model) =>
        Key(detected) is { Length: > 0 } a && Key(model) is { Length: > 0 } b && a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static string Key(string name)
    {
        var words = new string(name.Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !VendorWords.Contains(w) && !IsMemorySize(w));
        return string.Concat(words).ToLowerInvariant();
    }

    private static bool IsMemorySize(string word) =>
        (word.EndsWith("gb", StringComparison.OrdinalIgnoreCase) || word.EndsWith("mb", StringComparison.OrdinalIgnoreCase))
        && word.Length > 2 && word[..^2].All(char.IsDigit);
}
