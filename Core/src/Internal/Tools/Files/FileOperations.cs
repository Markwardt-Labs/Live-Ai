namespace Markwardt.LiveAi;

/// <summary>
/// The file tools that look through or move many files, within one store, whose parts may be elsewhere.
/// </summary>
internal interface IFileOperations
{
    /// <summary>
    /// Finds files by name.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="pattern">The glob pattern, which matches the name of a file, or its whole path when it has a <c>/</c>.</param>
    /// <param name="path">The folder to look in, as the AI wrote it, or <see langword="null" /> for everything.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>What the AI is told: the paths, or that there are none.</returns>
    Task<string> Find(IStore store, string pattern, string? path = null, CancellationToken cancellation = default);

    /// <summary>
    /// Searches the lines of text files.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="pattern">The regular expression.</param>
    /// <param name="path">The folder to search, as the AI wrote it, or <see langword="null" /> for everything.</param>
    /// <param name="glob">A glob pattern the files must match, as in <see cref="Find" />, or <see langword="null" /> for any.</param>
    /// <param name="ignoreCase">Whether case is ignored.</param>
    /// <param name="includesIgnored">Whether ignored files, as <see cref="IFolderWalker.Walk" /> says, are searched too.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>What the AI is told: the matching lines, or that there are none.</returns>
    Task<string> Search(IStore store, string pattern, string? path = null, string? glob = null, bool ignoreCase = false, bool includesIgnored = false, CancellationToken cancellation = default);

    /// <summary>
    /// Copies a file, or a folder with everything in it. The caller keeps other changes of the destination away.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="from">The path to copy, as the AI wrote it.</param>
    /// <param name="to">The path it goes to, as the AI wrote it; nothing may be there.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>What the AI is told.</returns>
    Task<string> Copy(IStore store, string from, string to, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="scanner">Looks through the files, or <see langword="null" /> for the default.</param>
internal sealed class FileOperations(IFileScanner? scanner = null) : IFileOperations
{
    private readonly IFileScanner scanner = scanner ?? new ElsewhereScanner(new FileScanner());

    /// <inheritdoc />
    public async Task<string> Find(IStore store, string pattern, string? path = null, CancellationToken cancellation = default)
    {
        IReadOnlyList<string> found = await scanner.Find(store, pattern, (path ?? string.Empty).Cleaned(), null, cancellation);
        return found.Count == 0 ? "No files found." : string.Join('\n', found.Order(StringComparer.Ordinal)) + (found.Count == scanner.FindLimit ? $"\n(stopped at {scanner.FindLimit} files)" : string.Empty);
    }

    /// <inheritdoc />
    public async Task<string> Search(IStore store, string pattern, string? path = null, string? glob = null, bool ignoreCase = false, bool includesIgnored = false, CancellationToken cancellation = default)
    {
        IReadOnlyList<FileMatch> matches = await scanner.Search(store, pattern, (path ?? string.Empty).Cleaned(), glob, ignoreCase, null, includesIgnored, cancellation);
        return matches.Count == 0 ? "No matches." : string.Join('\n', matches.Select(match => $"{match.Path}:{match.Line}:{match.Text}")) + (matches.Count == scanner.MatchLimit ? $"\n(stopped at {scanner.MatchLimit} matches)" : string.Empty);
    }

    /// <inheritdoc />
    public async Task<string> Copy(IStore store, string from, string to, CancellationToken cancellation = default)
    {
        string source = from.Cleaned();
        string target = to.Cleaned();
        await store.Copy(source, target, cancellation);
        return $"Copied {source} to {target}.";
    }
}
