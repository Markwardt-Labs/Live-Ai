namespace Markwardt.LiveAi;

/// <summary>
/// Goes through the files of a store, at any depth.
/// </summary>
internal interface IFolderWalker
{
    /// <summary>
    /// Lists every file below a folder, those of a folder before those of the folders in it, by name. It leaves out <c>.git</c>, does not enter a link to a folder, and passes over a folder that cannot be read.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="directory">The folder, which is the first part of every path that is returned.</param>
    /// <param name="without">Paths that are left out with everything in them, or <see langword="null" /> for none.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The paths of the files in the store, as they are found.</returns>
    IAsyncEnumerable<string> Walk(IStore store, string directory, IReadOnlyList<string>? without = null, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class FolderWalker : IFolderWalker
{
    /// <inheritdoc />
    public async IAsyncEnumerable<string> Walk(IStore store, string directory, IReadOnlyList<string>? without = null, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        Stack<string> pending = new([directory]);

        while (pending.Count > 0)
        {
            string current = pending.Pop();

            List<StoreEntry> entries;

            try
            {
                entries = await store.List(current, false, cancellation).Where(entry => without?.Contains(Join(current, entry.Path)) != true).ToListAsync(cancellation);
            }
            catch (Exception exception) when (current != directory && exception is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be read, or went away meanwhile, does not hide the others.
                continue;
            }

            foreach (StoreEntry entry in entries.Where(entry => !entry.IsDirectory).OrderBy(entry => entry.Path, StringComparer.Ordinal))
            {
                yield return Join(current, entry.Path);
            }

            foreach (StoreEntry entry in entries.Where(entry => entry.IsDirectory && !entry.IsLink && entry.Path != ".git").OrderByDescending(entry => entry.Path, StringComparer.Ordinal))
            {
                pending.Push(Join(current, entry.Path));
            }
        }
    }

    private string Join(string directory, string name)
        => directory.Length == 0 ? name : directory.EndsWith('/') ? directory + name : $"{directory}/{name}";
}
