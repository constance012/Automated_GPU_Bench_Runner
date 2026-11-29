using System.Text;

namespace GpuBenchRunner.Core.Steam;

/// <summary>
/// One key of a Valve KeyValues (VDF) text file: either a string value or a block of child keys. Keys compare without
/// case, as Steam does.
/// </summary>
public sealed class VdfNode
{
    private readonly List<VdfNode> _children = [];

    public VdfNode(string key, string? value = null)
    {
        Key = key;
        Value = value;
    }

    public string Key { get; }

    /// <summary>The string value; null for a block.</summary>
    public string? Value { get; }

    public IReadOnlyList<VdfNode> Children => _children;

    /// <summary>The first child named <paramref name="key"/>, or null.</summary>
    public VdfNode? this[string key] =>
        _children.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>A child's string value, or null.</summary>
    public string? Get(string key) => this[key]?.Value;

    internal void Add(VdfNode child) => _children.Add(child);
}

/// <summary>
/// Reads Steam's text VDF files (<c>libraryfolders.vdf</c>, <c>appmanifest_*.acf</c>, <c>loginusers.vdf</c>): quoted
/// keys and values, <c>{ }</c> blocks, <c>//</c> comments, and backslash escapes in strings.
/// </summary>
public static class Vdf
{
    /// <summary>Parses the whole text into a root node holding the file's top-level keys.</summary>
    public static VdfNode Parse(string text)
    {
        var root = new VdfNode(string.Empty);
        var stack = new Stack<VdfNode>();
        stack.Push(root);
        var position = 0;
        string? pendingKey = null;

        while (NextToken(text, ref position, out var token, out var quoted))
        {
            if (!quoted && token == "{")
            {
                var block = new VdfNode(pendingKey ?? throw new FormatException("A VDF block has no key."));
                stack.Peek().Add(block);
                stack.Push(block);
                pendingKey = null;
            }
            else if (!quoted && token == "}")
            {
                if (stack.Count == 1)
                    throw new FormatException("A VDF file closes more blocks than it opens.");
                stack.Pop();
                pendingKey = null;
            }
            else if (pendingKey is null)
            {
                pendingKey = token;
            }
            else
            {
                stack.Peek().Add(new VdfNode(pendingKey, token));
                pendingKey = null;
            }
        }

        return root;
    }

    private static bool NextToken(string text, ref int position, out string token, out bool quoted)
    {
        token = string.Empty;
        quoted = false;
        while (position < text.Length)
        {
            var c = text[position];
            if (char.IsWhiteSpace(c))
            {
                position++;
                continue;
            }

            if (c == '/' && position + 1 < text.Length && text[position + 1] == '/')
            {
                while (position < text.Length && text[position] != '\n')
                    position++;
                continue;
            }

            if (c is '{' or '}')
            {
                token = c.ToString();
                position++;
                return true;
            }

            if (c == '"')
            {
                quoted = true;
                token = ReadQuoted(text, ref position);
                return true;
            }

            var start = position;
            while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not ('{' or '}' or '"'))
                position++;
            token = text[start..position];
            return true;
        }

        return false;
    }

    /// <summary>Reads a quoted string at <paramref name="position"/>, which points at its opening quote.</summary>
    internal static string ReadQuoted(string text, ref int position)
    {
        var sb = new StringBuilder();
        position++; // opening quote
        while (position < text.Length)
        {
            var c = text[position++];
            if (c == '"')
                return sb.ToString();
            if (c == '\\' && position < text.Length)
            {
                var next = text[position++];
                sb.Append(next switch
                {
                    'n' => '\n',
                    't' => '\t',
                    _ => next,
                });
                continue;
            }

            sb.Append(c);
        }

        throw new FormatException("A VDF string is not closed.");
    }
}
