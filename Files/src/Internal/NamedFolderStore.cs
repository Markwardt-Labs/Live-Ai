namespace Markwardt.LiveAi;

/// <summary>
/// A folder outside the workspace under the name it has in paths, as the library's own view has it, so that what is found there is named as it would be found there. It is only looked through; every other path is the workspace's.
/// </summary>
/// <param name="name">The first part of a path in the folder.</param>
/// <param name="folder">The folder.</param>
/// <param name="workspace">The workspace.</param>
internal sealed class NamedFolderStore(string name, DiskStore folder, DiskStore workspace) : IStore, IStoreBoundaries
{
    /// <inheritdoc />
    public IAsyncEnumerable<StoreEntry> List(string directory, bool recursive = false, CancellationToken cancellation = default)
    {
        (DiskStore store, string path) = Route(directory);
        return store.List(path, recursive, cancellation);
    }

    /// <inheritdoc />
    public Task<Stream> Open(string path, StoreOpenMode mode, CancellationToken cancellation = default)
    {
        (DiskStore store, string inner) = Route(path);
        return mode == StoreOpenMode.Read ? store.Open(inner, mode, cancellation) : throw Refusal(path);
    }

    /// <inheritdoc />
    public Task<bool> IsFolder(string path, CancellationToken cancellation = default)
    {
        (DiskStore store, string inner) = Route(path);
        return store.IsFolder(inner, cancellation);
    }

    /// <inheritdoc />
    public Task<long> GetSize(string path, CancellationToken cancellation = default)
    {
        (DiskStore store, string inner) = Route(path);
        return store.GetSize(inner, cancellation);
    }

    /// <inheritdoc />
    public Task CreateFolder(string path, CancellationToken cancellation = default)
        => throw Refusal(path);

    /// <inheritdoc />
    public Task Delete(string path, CancellationToken cancellation = default)
        => throw Refusal(path);

    /// <inheritdoc />
    public Task Move(string from, string to, CancellationToken cancellation = default)
        => throw Refusal(from);

    /// <inheritdoc />
    public Task Copy(string from, string to, CancellationToken cancellation = default)
        => throw Refusal(to);

    /// <inheritdoc />
    public bool IsBoundary(string folder)
        => folder == name;

    private (DiskStore Store, string Path) Route(string path)
    {
        if (path == name)
        {
            return (folder, ".");
        }

        return path.StartsWith(name + "/", StringComparison.Ordinal) ? (folder, path[(name.Length + 1)..]) : (workspace, path);
    }

    private NotSupportedException Refusal(string path)
        => new($"'{path}' can only be read here.");
}
