namespace Markwardt.LiveAi;

/// <summary>
/// Goes through the files of a store, at any depth.
/// </summary>
internal interface IFolderWalker
{
    /// <summary>
    /// Lists every file below a folder, those of a folder before those of the folders in it, by name. It leaves out <c>.git</c>, does not enter a link to a folder, and passes over a folder that cannot be read.
    /// </summary>
    /// <remarks>
    /// Ignored files are those the <c>.gitignore</c> files in the store say git leaves out: of the folder, of the folders below it, and of those around it as far as its repository goes. When the folder is itself left out by one around it, only the files from the folder down are read. A full path, and one that climbs out of the store, is held to the same rules as the path in the store where it lands there, and outside the store only to those of a repository. Rules do not reach into a <see cref="IStoreBoundaries">place of its own</see> or into another repository.
    /// </remarks>
    /// <param name="store">The store.</param>
    /// <param name="directory">The folder, which is the first part of every path that is returned.</param>
    /// <param name="without">Paths that are left out with everything in them, or <see langword="null" /> for none.</param>
    /// <param name="skipsIgnored">Whether ignored files are left out.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The paths of the files in the store, as they are found.</returns>
    IAsyncEnumerable<string> Walk(IStore store, string directory, IReadOnlyList<string>? without = null, bool skipsIgnored = false, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="reader">Reads the <c>.gitignore</c> files, or <see langword="null" /> for the default.</param>
internal sealed class FolderWalker(IBoundedReader? reader = null) : IFolderWalker
{
    private readonly IBoundedReader reader = reader ?? new BoundedReader();

    /// <inheritdoc />
    public async IAsyncEnumerable<string> Walk(IStore store, string directory, IReadOnlyList<string>? without = null, bool skipsIgnored = false, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        // Rules are found by where the folders are, which a path that climbs out of the store does not say.
        if (skipsIgnored && !Path.IsPathRooted(directory) && directory.Resolved() is null && Top(store) is { } root)
        {
            // Refuses the path as it was given, where the store does not take it or there is no folder.
            await store.List(directory, false, cancellation).Take(1).ToListAsync(cancellation);
            string full = Path.GetFullPath(directory, root).Replace(Path.DirectorySeparatorChar, '/');

            await foreach (string file in Walk(store, full, without, skipsIgnored, cancellation))
            {
                yield return Join(directory, file[full.Length..].TrimStart('/'));
            }

            yield break;
        }

        Stack<(string Folder, IIgnoreRules? Rules)> pending = new([(directory, skipsIgnored ? await Around(store, directory, cancellation) : null)]);

        while (pending.Count > 0)
        {
            (string current, IIgnoreRules? around) = pending.Pop();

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

            IIgnoreRules? rules = around is null ? null : await Within(store, current, entries, around, cancellation);

            foreach (StoreEntry entry in entries.Where(entry => !entry.IsDirectory).OrderBy(entry => entry.Path, StringComparer.Ordinal))
            {
                string file = Join(current, entry.Path);

                if (rules?.Ignores(file, false) != true)
                {
                    yield return file;
                }
            }

            foreach (StoreEntry entry in entries.Where(entry => entry.IsDirectory && !entry.IsLink && entry.Path != ".git").OrderByDescending(entry => entry.Path, StringComparer.Ordinal))
            {
                string folder = Join(current, entry.Path);

                if (rules is not null && IsBoundary(store, folder))
                {
                    pending.Push((folder, new IgnoreRules()));
                }
                else if (rules?.Ignores(folder, true) != true)
                {
                    pending.Push((folder, rules));
                }
            }
        }
    }

    // The rules that hold where the walk starts, from the folders above it.
    private async Task<IIgnoreRules> Around(IStore store, string directory, CancellationToken cancellation = default)
    {
        List<(string Folder, List<StoreEntry> Entries)> above = [];
        bool isInRepository = false;
        // A full path can land in the store, whose top is then as far as the rules count, as for a path in it.
        string? top = Path.IsPathRooted(directory) ? Top(store) : null;
        bool isWithin = IsAt(store, directory, top);

        for (string below = directory; !isInRepository && !isWithin && !IsBoundary(store, below) && Parent(below) is { } parent; below = parent)
        {
            try
            {
                List<StoreEntry> entries = await store.List(parent, false, cancellation).ToListAsync(cancellation);
                above.Add((parent, entries));
                isInRepository = entries.Any(entry => entry.Path == ".git");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Nothing is ignored on account of what cannot be read.
            }

            isWithin = IsAt(store, parent, top);
        }

        IIgnoreRules rules = new IgnoreRules();

        // Outside the store's own folder only a repository says what belongs together.
        if (Path.IsPathRooted(directory) && !isInRepository && !isWithin)
        {
            return rules;
        }

        for (int index = above.Count - 1; index >= 0; index--)
        {
            rules = await Within(store, above[index].Folder, above[index].Entries, rules, cancellation);

            if (rules.Ignores(index == 0 ? directory.TrimEnd('/') : above[index - 1].Folder, true))
            {
                return new IgnoreRules();
            }
        }

        return rules;
    }

    // The rules that hold for what is in a folder.
    private async Task<IIgnoreRules> Within(IStore store, string folder, List<StoreEntry> entries, IIgnoreRules around, CancellationToken cancellation = default)
    {
        IIgnoreRules rules = entries.Any(entry => entry.Path == ".git") ? new IgnoreRules() : around;

        if (!entries.Any(entry => entry is { Path: ".gitignore", IsDirectory: false, IsLink: false }))
        {
            return rules;
        }

        try
        {
            return await reader.TryReadText(store, Join(folder, ".gitignore"), cancellation) is { } content ? rules.With(folder, content) : rules;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return rules;
        }
    }

    // The full path of the store's own folder, where it is one on disk.
    private string? Top(IStore store)
        => store.IdentifyPath(string.Empty) is (null, var path) && Path.IsPathRooted(path) ? Path.TrimEndingDirectorySeparator(path) : null;

    private bool IsAt(IStore store, string folder, string? top)
        => top is not null && Path.IsPathRooted(folder) && store.IdentifyPath(folder) is (null, var path) && string.Equals(Path.TrimEndingDirectorySeparator(path), top, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private bool IsBoundary(IStore store, string folder)
        => (store as IStoreBoundaries)?.IsBoundary(folder) == true;

    private string? Parent(string directory)
    {
        string path = directory.TrimEnd('/');
        int slash = path.LastIndexOf('/');

        if (path.Length == 0)
        {
            return null;
        }

        return slash switch
        {
            < 0 => Path.IsPathRooted(path) ? null : string.Empty,
            0 => "/",
            _ => path[..slash]
        };
    }

    private string Join(string directory, string name)
        => directory.Length == 0 ? name : directory.EndsWith('/') ? directory + name : $"{directory}/{name}";
}
