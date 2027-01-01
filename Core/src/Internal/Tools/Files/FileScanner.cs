namespace Markwardt.LiveAi;

/// <summary>
/// Looks through the files of a store. It knows nothing of a session, the web, logging or how tools are served, so that it can also run in a program of its own where the files are.
/// </summary>
internal interface IFileScanner
{
    /// <summary>
    /// Gets the most files that are found.
    /// </summary>
    int FindLimit { get; }

    /// <summary>
    /// Gets the most lines that are found.
    /// </summary>
    int MatchLimit { get; }

    /// <summary>
    /// Finds files by name.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="pattern">The glob pattern, which matches the name of a file, or its whole path when it has a <c>/</c>.</param>
    /// <param name="directory">The folder to look in, which is empty for everything.</param>
    /// <param name="without">Paths that are left out with everything in them, or <see langword="null" /> for none.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The paths, in the order of <see cref="WalkOrder" />, up to <see cref="FindLimit" />.</returns>
    Task<IReadOnlyList<string>> Find(IStore store, string pattern, string directory, IReadOnlyList<string>? without = null, CancellationToken cancellation = default);

    /// <summary>
    /// Searches the lines of text files, passing over those that are binary, too large or cannot be read.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="pattern">The regular expression.</param>
    /// <param name="directory">The folder to search, which is empty for everything.</param>
    /// <param name="glob">A glob pattern the files must match, as in <see cref="Find" />, or <see langword="null" /> for any.</param>
    /// <param name="ignoreCase">Whether case is ignored.</param>
    /// <param name="without">Paths that are left out with everything in them, or <see langword="null" /> for none.</param>
    /// <param name="includesIgnored">Whether ignored files, as <see cref="IFolderWalker.Walk" /> says, are searched too.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The lines, by file in the order of <see cref="WalkOrder" />, up to <see cref="MatchLimit" />.</returns>
    Task<IReadOnlyList<FileMatch>> Search(IStore store, string pattern, string directory, string? glob = null, bool ignoreCase = false, IReadOnlyList<string>? without = null, bool includesIgnored = false, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="reader">Reads the files, or <see langword="null" /> for the default.</param>
/// <param name="walker">Goes through the folders, or <see langword="null" /> for the default.</param>
internal sealed class FileScanner(IBoundedReader? reader = null, IFolderWalker? walker = null) : IFileScanner
{
    private readonly IBoundedReader reader = reader ?? new BoundedReader();

    private readonly IFolderWalker walker = walker ?? new FolderWalker();

    private readonly int lineLength = 300;

    private readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public int FindLimit => 1000;

    /// <inheritdoc />
    public int MatchLimit => 200;

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> Find(IStore store, string pattern, string directory, IReadOnlyList<string>? without = null, CancellationToken cancellation = default)
    {
        Func<string, bool> isWanted = Glob(pattern);
        List<string> found = [];

        await foreach (string file in walker.Walk(store, directory, without, false, cancellation))
        {
            if (isWanted(file))
            {
                found.Add(file);

                if (found.Count == FindLimit)
                {
                    break;
                }
            }
        }

        return found;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FileMatch>> Search(IStore store, string pattern, string directory, string? glob = null, bool ignoreCase = false, IReadOnlyList<string>? without = null, bool includesIgnored = false, CancellationToken cancellation = default)
    {
        Regex expression = new(pattern, ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None, timeout);
        Func<string, bool>? isWanted = glob is null ? null : Glob(glob);
        List<FileMatch> matches = [];

        await foreach (string file in walker.Walk(store, directory, without, !includesIgnored, cancellation))
        {
            if (isWanted?.Invoke(file) == false)
            {
                continue;
            }

            string? text;

            try
            {
                text = await reader.TryReadText(store, file, cancellation);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (text is null)
            {
                continue;
            }

            string[] lines = text.Split('\n');

            for (int index = 0; index < lines.Length && matches.Count < MatchLimit; index++)
            {
                string line = lines[index].TrimEnd('\r');

                if (expression.IsMatch(line))
                {
                    matches.Add(new FileMatch(file, index + 1, line.Shortened(lineLength)));
                }
            }

            if (matches.Count == MatchLimit)
            {
                break;
            }
        }

        return matches;
    }

    private Func<string, bool> Glob(string pattern)
    {
        StringBuilder expression = new("^");

        for (int index = 0; index < pattern.Length; index++)
        {
            char character = pattern[index];

            if (character == '*' && index + 1 < pattern.Length && pattern[index + 1] == '*')
            {
                bool slash = index + 2 < pattern.Length && pattern[index + 2] == '/';
                expression.Append(slash ? "(?:.*/)?" : ".*");
                index += slash ? 2 : 1;
            }
            else if (character == '*')
            {
                expression.Append("[^/]*");
            }
            else if (character == '?')
            {
                expression.Append("[^/]");
            }
            else
            {
                expression.Append(Regex.Escape(character.ToString()));
            }
        }

        Regex glob = new(expression.Append('$').ToString(), RegexOptions.None, timeout);
        bool isWhole = pattern.Contains('/');
        return file => glob.IsMatch(isWhole ? file : file[(file.LastIndexOf('/') + 1)..]);
    }
}
