using System.Text;
using System.Text.RegularExpressions;

namespace GpuBenchRunner.Core.Naming;

/// <summary>
/// Turns a per-step filename template such as <c>{brand}_{model}_{variant}_{suffix}_FurMark_{minutes}_Mins</c>
/// into a safe file name such as <c>Galax_GTX_750_Slim_OC_FurMark_10_Mins.png</c>.
/// </summary>
/// <remarks>
/// Rules:
/// <list type="bullet">
/// <item>Tokens <c>{brand}</c>, <c>{model}</c>, <c>{variant}</c>, <c>{suffix}</c> (case-insensitive) are replaced
/// with the card's values; <c>{game}</c> and <c>{preset}</c> with the step's own (the Game step's game and graphics
/// preset), blank for other steps; <c>{minutes}</c> with the step's timer. Any other token is an error.</item>
/// <item>The result is split into words. Letters, digits, '.' and '+' belong to a word; every other character
/// (space, '_', '-', '/', parentheses, ...) separates words.</item>
/// <item>Empty words are dropped, so a blank token leaves no stray '_'. Leading/trailing dots are trimmed.</item>
/// <item>Words are cased per <see cref="CaseStyle"/> and joined with '_'.</item>
/// </list>
/// </remarks>
public static partial class FileNameBuilder
{
    public const string Extension = ".png";

    public static IReadOnlyList<string> KnownTokens { get; } = ["brand", "model", "variant", "suffix", "game", "preset", "minutes"];

    /// <summary>The tokens a step fills itself rather than the card, from its options (the Game step's).</summary>
    public static IReadOnlyList<string> StepTokens { get; } = ["game", "preset"];

    /// <summary>The step's timer in minutes, e.g. FurMark's 10.</summary>
    public const string MinutesToken = "minutes";

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex TokenRegex();

    /// <summary>Throws <see cref="FileNameTemplateException"/> if the template is unusable.</summary>
    public static void Validate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
            throw new FileNameTemplateException("Filename template is empty.");

        foreach (Match m in TokenRegex().Matches(template))
        {
            var name = m.Groups[1].Value.Trim();
            if (!KnownTokens.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                throw new FileNameTemplateException(
                    $"Unknown token '{m.Value}' in template '{template}'. Known tokens: {string.Join(", ", KnownTokens.Select(t => "{" + t + "}"))}.");
            }
        }

        var leftover = TokenRegex().Replace(template, string.Empty);
        if (leftover.Contains('{') || leftover.Contains('}'))
            throw new FileNameTemplateException($"Unbalanced brace in template '{template}'.");
    }

    /// <summary>Builds the file name without extension.</summary>
    public static string BuildBaseName(string template, CardInfo card, CaseStyle style, IReadOnlyDictionary<string, string>? stepValues = null)
    {
        var words = SplitWords(Fill(template, card, stepValues));
        if (words.Count == 0)
            throw new FileNameTemplateException($"Template '{template}' produced an empty file name for {card}.");

        return string.Join('_', words.Select(w => ApplyCase(w, style)));
    }

    /// <summary>Builds the file name including the <c>.png</c> extension.</summary>
    public static string BuildFileName(string template, CardInfo card, CaseStyle style, IReadOnlyDictionary<string, string>? stepValues = null) =>
        BuildBaseName(template, card, style, stepValues) + Extension;

    /// <summary>Builds the full output path inside <paramref name="folder"/>.</summary>
    public static string BuildPath(string folder, string template, CardInfo card, CaseStyle style)
    {
        if (string.IsNullOrWhiteSpace(folder))
            throw new ArgumentException("Output folder is empty.", nameof(folder));
        return Path.Combine(folder, BuildFileName(template, card, style));
    }

    /// <summary>
    /// Builds a folder name such as <c>GTX 750</c> from a template such as <c>{model}</c>. Unlike file names,
    /// words keep their spaces and case; characters Windows forbids in names become spaces, runs of spaces
    /// collapse, and leading/trailing spaces and dots are trimmed.
    /// </summary>
    public static string BuildFolderName(string template, CardInfo card, IReadOnlyDictionary<string, string>? stepValues = null)
    {
        var filled = Fill(template, card, stepValues);
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(filled.Select(c => invalid.Contains(c) ? ' ' : c).ToArray());
        var name = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.');

        if (name.Length == 0)
            throw new FileNameTemplateException($"Folder template '{template}' produced an empty folder name for {card}.");
        return name;
    }

    private static string Fill(string template, CardInfo card, IReadOnlyDictionary<string, string>? stepValues = null)
    {
        ArgumentNullException.ThrowIfNull(card);
        Validate(template);

        return TokenRegex().Replace(template, m => m.Groups[1].Value.Trim().ToLowerInvariant() switch
        {
            "brand" => card.Brand ?? string.Empty,
            "model" => card.Model ?? string.Empty,
            "variant" => card.Variant ?? string.Empty,
            "suffix" => card.Suffix ?? string.Empty,
            var name when stepValues is not null && stepValues.TryGetValue(name, out var value) => value ?? string.Empty,
            _ => string.Empty, // unreachable: Validate rejects unknown tokens
        });
    }

    internal static List<string> SplitWords(string text)
    {
        var words = new List<string>();
        var current = new StringBuilder();

        void Flush()
        {
            var word = current.ToString().Trim('.');
            if (word.Length > 0)
                words.Add(word);
            current.Clear();
        }

        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c) || c is '.' or '+')
                current.Append(c);
            else
                Flush();
        }
        Flush();
        return words;
    }

    internal static string ApplyCase(string word, CaseStyle style) => style switch
    {
        CaseStyle.LowerSnake => word.ToLowerInvariant(),
        CaseStyle.AsTyped => word,
        _ => throw new ArgumentOutOfRangeException(nameof(style), style, null),
    };
}
