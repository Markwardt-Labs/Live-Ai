namespace Markwardt.LiveAi;

/// <summary>
/// The rules of the <c>.gitignore</c> files that hold in a folder, which say what git leaves out there.
/// </summary>
internal interface IIgnoreRules
{
    /// <summary>
    /// Adds the rules of the <c>.gitignore</c> file of a folder, which come before those there are.
    /// </summary>
    /// <param name="folder">The folder of the file, as it is part of the paths that are asked about, which is empty for the top.</param>
    /// <param name="content">The content of the file.</param>
    /// <returns>The rules with those added.</returns>
    IIgnoreRules With(string folder, string content);

    /// <summary>
    /// Tells whether the rules leave a file or a folder out. What is in a folder that is left out is not asked about.
    /// </summary>
    /// <param name="path">The path, with <c>/</c> between the names, below every folder whose rules were added.</param>
    /// <param name="isFolder">Whether it is a folder.</param>
    /// <returns>Whether it is left out.</returns>
    bool Ignores(string path, bool isFolder);
}

/// <inheritdoc />
internal sealed class IgnoreRules : IIgnoreRules
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IgnoreRules" /> class without any rules.
    /// </summary>
    public IgnoreRules()
    {
    }

    private IgnoreRules(IgnoreRules parent, string folder, IReadOnlyList<Rule> rules)
    {
        this.parent = parent;
        this.folder = folder;
        this.rules = rules;
    }

    private readonly IgnoreRules? parent;

    private readonly string folder = string.Empty;

    private readonly IReadOnlyList<Rule> rules = [];

    /// <inheritdoc />
    public IIgnoreRules With(string folder, string content)
    {
        List<Rule> added = [.. content.TrimStart('\uFEFF').Split('\n').Select(Parse).OfType<Rule>()];
        return added.Count == 0 ? this : new IgnoreRules(this, folder, added);
    }

    /// <inheritdoc />
    public bool Ignores(string path, bool isFolder)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];

        for (IgnoreRules? level = this; level is not null; level = level.parent)
        {
            string relative = level.folder.Length == 0 ? path : path[(level.folder.TrimEnd('/').Length + 1)..];

            // The last rule of a file that matches decides, and a file deeper down before those above it.
            for (int index = level.rules.Count - 1; index >= 0; index--)
            {
                Rule rule = level.rules[index];

                if ((!rule.IsFolderOnly || isFolder) && rule.Matches(relative, name))
                {
                    return !rule.IsNegated;
                }
            }
        }

        return false;
    }

    private Rule? Parse(string text)
    {
        string line = text.TrimEnd('\r');
        int end = line.Length;

        while (end > 0 && line[end - 1] == ' ' && !IsEscaped(line, end - 1))
        {
            end--;
        }

        line = line[..end];

        if (line.Length == 0 || line[0] == '#' || line.Length > 1000)
        {
            return null;
        }

        bool isNegated = line[0] == '!';
        line = isNegated ? line[1..] : line;
        bool isFolderOnly = line.EndsWith('/');
        // Only one, as git takes it, so that a pattern that ends in two matches nothing.
        line = isFolderOnly ? line[..^1] : line;
        // A slash anywhere but at the end ties a pattern to the folder of its file.
        bool isAnchored = line.Contains('/');
        line = line.StartsWith('/') ? line[1..] : line;
        return line.Length > 0 && Matcher(line, isAnchored) is { } matches ? new Rule(matches, isNegated, isFolderOnly) : null;
    }

    private bool IsEscaped(string line, int index)
    {
        int slashes = 0;

        while (index - slashes > 0 && line[index - slashes - 1] == '\\')
        {
            slashes++;
        }

        return slashes % 2 == 1;
    }

    // Most patterns are a name or an ending, which need no expression.
    private Func<string, string, bool>? Matcher(string pattern, bool isAnchored)
    {
        ReadOnlySpan<char> special = "*?[\\";

        if (pattern.AsSpan().IndexOfAny(special) < 0)
        {
            return isAnchored ? (relative, _) => relative == pattern : (_, name) => name == pattern;
        }

        if (!isAnchored && pattern[0] == '*' && pattern.AsSpan(1).IndexOfAny(special) < 0)
        {
            string ending = pattern[1..];
            return (_, name) => name.EndsWith(ending, StringComparison.Ordinal);
        }

        if (Expression(pattern, isAnchored) is not { } expression)
        {
            return null;
        }

        return isAnchored ? (relative, _) => expression.IsMatch(relative) : (_, name) => expression.IsMatch(name);
    }

    private Regex? Expression(string pattern, bool isAnchored)
    {
        StringBuilder expression = new("^");

        for (int index = 0; index < pattern.Length; index++)
        {
            char character = pattern[index];

            if (character == '*')
            {
                int next = index;

                while (next < pattern.Length && pattern[next] == '*')
                {
                    next++;
                }

                // Git compares the plain start of a pattern with a slash by itself, after which stars that follow it are at the start of one.
                bool isAtStart = index == 0 || pattern[index - 1] == '/' || isAnchored && pattern.AsSpan(0, index).IndexOfAny("*?[\\") < 0;
                bool isAnyDepth = next - index >= 2 && isAtStart && (next == pattern.Length || pattern[next] == '/');

                if (!isAnyDepth)
                {
                    expression.Append("[^/]*");
                    index = next - 1;
                }
                else if (next == pattern.Length)
                {
                    expression.Append(index > 0 && pattern[index - 1] == '/' ? ".+" : ".*");
                    index = next - 1;
                }
                else
                {
                    expression.Append("(?:.*/)?");
                    index = next;
                }
            }
            else if (character == '?')
            {
                expression.Append("[^/]");
            }
            else if (character == '[')
            {
                if (Set(pattern, index, expression) is not { } last)
                {
                    return null;
                }

                index = last;
            }
            else if (character == '\\')
            {
                if (index + 1 == pattern.Length)
                {
                    return null;
                }

                expression.Append(Regex.Escape(pattern[++index].ToString()));
            }
            else
            {
                expression.Append(Regex.Escape(character.ToString()));
            }
        }

        try
        {
            // Anyone who can write a file of the workspace writes these, so no pattern may take long to match.
            return new Regex(expression.Append("\\z").ToString(), RegexOptions.NonBacktracking | RegexOptions.Singleline | RegexOptions.CultureInvariant);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    // Translates a set in brackets and gives the index of the bracket that ends it.
    private int? Set(string pattern, int start, StringBuilder expression)
    {
        int index = start + 1;
        bool isNegated = index < pattern.Length && pattern[index] is '!' or '^';
        index += isNegated ? 1 : 0;
        StringBuilder members = new();

        for (bool isFirst = true; index < pattern.Length && (isFirst || pattern[index] != ']'); isFirst = false)
        {
            if (pattern.AsSpan(index).StartsWith("[:", StringComparison.Ordinal) && pattern.IndexOf(":]", index + 2, StringComparison.Ordinal) is int close and >= 0)
            {
                string? named = pattern[(index + 2)..close] switch
                {
                    "alnum" => "a-zA-Z0-9",
                    "alpha" => "a-zA-Z",
                    "digit" => "0-9",
                    "lower" => "a-z",
                    "space" => "\\s",
                    "upper" => "A-Z",
                    "xdigit" => "0-9a-fA-F",
                    _ => null
                };

                if (named is null)
                {
                    return null;
                }

                members.Append(named);
                index = close + 2;
                continue;
            }

            char from = Member(pattern, ref index);
            members.Append(Escaped(from));

            if (index + 1 < pattern.Length && pattern[index] == '-' && pattern[index + 1] != ']')
            {
                index++;
                char to = Member(pattern, ref index);

                // A range that runs backwards adds nothing to git.
                if (to >= from)
                {
                    members.Append('-').Append(Escaped(to));
                }
            }
        }

        if (index >= pattern.Length)
        {
            return null;
        }

        expression.Append(isNegated ? $"[^/{members}]" : $"[{members}-[/]]");
        return index;
    }

    private char Member(string pattern, ref int index)
    {
        index += pattern[index] == '\\' && index + 1 < pattern.Length ? 1 : 0;
        return pattern[index++];
    }

    private string Escaped(char member)
        => member is '\\' or ']' or '[' or '^' or '-' ? $"\\{member}" : member.ToString();

    private sealed record Rule(Func<string, string, bool> Matches, bool IsNegated, bool IsFolderOnly);
}
