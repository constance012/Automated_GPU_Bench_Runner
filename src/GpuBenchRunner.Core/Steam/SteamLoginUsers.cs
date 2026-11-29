using System.Text.RegularExpressions;

namespace GpuBenchRunner.Core.Steam;

/// <summary>
/// Steam's offline mode in <c>config\loginusers.vdf</c>: each signed-in account has <c>WantsOfflineMode</c> (Steam
/// starts offline when it is <c>1</c>; Go Offline in Steam's menu sets it) and <c>SkipOfflineModeWarning</c>. The
/// account is the one marked <c>MostRecent</c>, else the only one, else the one that signs in by itself. Edits change
/// only those two lines of that account (added when missing), keeping the rest of the file as it is. Steam rewrites the
/// file while it runs, so it is edited only while Steam is closed.
/// </summary>
public static class SteamLoginUsers
{
    public const string WantsOfflineMode = "WantsOfflineMode";
    public const string SkipOfflineModeWarning = "SkipOfflineModeWarning";

    /// <summary>The file in Steam's folder.</summary>
    public static string PathFor(string steamDir) => Path.Combine(steamDir, "config", "loginusers.vdf");

    /// <summary>
    /// Whether the account Steam signs in with is set to start offline; null when the file lists no account.
    /// </summary>
    public static bool? IsOffline(string text) =>
        FindAccount(text) is { } account ? account.Node.Get(WantsOfflineMode) == "1" : null;

    /// <summary>The text with the account set to start offline without Steam's offline warning.</summary>
    public static string SetOffline(string text)
    {
        var account = FindAccount(text) ?? throw new FormatException("loginusers.vdf lists no Steam account.");
        var lines = SplitLines(text, out var newline);
        var (open, close) = BlockLines(lines, account.Index);
        var indent = KeyIndent(lines, open, close);

        foreach (var key in new[] { WantsOfflineMode, SkipOfflineModeWarning })
        {
            var at = -1;
            for (var i = open + 1; i < close; i++)
            {
                if (KeyLine(key).IsMatch(lines[i]))
                {
                    at = i;
                    break;
                }
            }

            if (at >= 0)
            {
                lines[at] = KeyLine(key).Replace(lines[at], m => m.Groups["head"].Value + "\"1\"");
            }
            else
            {
                lines.Insert(close, $"{indent}\"{key}\"\t\t\"1\"");
                close++;
            }
        }

        return string.Join(newline, lines);
    }

    private sealed record Account(VdfNode Node, int Index);

    /// <summary>The account Steam signs in with, and its position among the <c>users</c> entries.</summary>
    private static Account? FindAccount(string text)
    {
        var users = Vdf.Parse(text)["users"];
        var accounts = users?.Children.Where(c => c.Value is null).ToList() ?? [];
        if (accounts.Count == 0)
            return null;

        var chosen = accounts.FirstOrDefault(a => a.Get("MostRecent") == "1")
                     ?? (accounts.Count == 1 ? accounts[0] : null)
                     ?? accounts.FirstOrDefault(a => a.Get("AutoLogin") == "1")
                     ?? accounts[0];
        return new Account(chosen, accounts.IndexOf(chosen));
    }

    /// <summary>The lines of the account's <c>{</c> and <c>}</c>: the <paramref name="index"/>th block inside <c>users</c>.</summary>
    private static (int Open, int Close) BlockLines(IReadOnlyList<string> lines, int index)
    {
        var depth = 0;
        var seen = -1;
        var open = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            foreach (var c in Unquoted(lines[i]))
            {
                if (c == '{')
                {
                    depth++;
                    if (depth == 2 && ++seen == index)
                        open = i;
                }
                else if (c == '}')
                {
                    if (depth == 2 && open >= 0)
                        return (open, i);
                    depth--;
                }
            }
        }

        throw new FormatException("loginusers.vdf: the account's block is not closed.");
    }

    /// <summary>The indentation of the account's keys (two tabs in Steam's own file).</summary>
    private static string KeyIndent(IReadOnlyList<string> lines, int open, int close)
    {
        for (var i = open + 1; i < close; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith('"'))
                return lines[i][..(lines[i].Length - trimmed.Length)];
        }

        var braceIndent = lines[open][..(lines[open].Length - lines[open].TrimStart().Length)];
        return braceIndent + "\t";
    }

    /// <summary>The line's characters outside quoted strings, so a brace in an account name is not counted.</summary>
    private static IEnumerable<char> Unquoted(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes && c == '\\')
            {
                i++;
                continue;
            }

            if (c == '"')
                inQuotes = !inQuotes;
            else if (!inQuotes)
                yield return c;
        }
    }

    private static List<string> SplitLines(string text, out string newline)
    {
        newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return [.. text.Split(newline)];
    }

    private static Regex KeyLine(string key) =>
        new($"^(?<head>\\s*\"{Regex.Escape(key)}\"\\s+)\"[^\"]*\"", RegexOptions.IgnoreCase);
}
