namespace Markwardt.LiveAi;

/// <summary>
/// Looks through a store of which a part may be elsewhere: that part is left to the program that runs there, and what is here is put in at its place, so that the result is the same as if everything were here.
/// </summary>
/// <param name="here">Looks through what is here.</param>
internal sealed class ElsewhereScanner(IFileScanner here) : IFileScanner
{
    private readonly WalkOrder order = new();

    // A line comes shortened to less than this, unless something else than our program answered.
    private readonly int lineLimit = 400;

    /// <inheritdoc />
    public int FindLimit => here.FindLimit;

    /// <inheritdoc />
    public int MatchLimit => here.MatchLimit;

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> Find(IStore store, string pattern, string directory, IReadOnlyList<string>? without = null, CancellationToken cancellation = default)
        => (store as IElsewhere)?.Locate(directory) is not { } part
            ? await here.Find(store, pattern, directory, without, cancellation)
            : [.. (await Join(
                part,
                () => part.Program.Find(pattern, part.Path, [.. part.Here, .. without ?? []], cancellation),
                folder => here.Find(store, pattern, folder, without, cancellation))).OrderBy(path => path, order).Take(FindLimit)];

    /// <inheritdoc />
    public async Task<IReadOnlyList<FileMatch>> Search(IStore store, string pattern, string directory, string? glob = null, bool ignoreCase = false, IReadOnlyList<string>? without = null, CancellationToken cancellation = default)
        => (store as IElsewhere)?.Locate(directory) is not { } part
            ? await here.Search(store, pattern, directory, glob, ignoreCase, without, cancellation)
            : [.. (await Join(
                part,
                () => part.Program.Search(pattern, part.Path, glob, ignoreCase, [.. part.Here, .. without ?? []], cancellation),
                folder => here.Search(store, pattern, folder, glob, ignoreCase, without, cancellation))).OrderBy(match => match.Path, order).Take(MatchLimit).Select(match => match with { Text = match.Text.Shortened(lineLimit) })];

    private async Task<List<T>> Join<T>(ElsewherePart part, Func<Task<IReadOnlyList<T>>> there, Func<string, Task<IReadOnlyList<T>>> look)
    {
        List<T> all = [.. await there()];

        foreach (string folder in part.Here)
        {
            try
            {
                all.AddRange(await look(folder));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // As for any other folder below the one that is looked through.
            }
        }

        return all;
    }
}
