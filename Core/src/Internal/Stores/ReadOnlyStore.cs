namespace Markwardt.LiveAi;

/// <summary>
/// The files of a workspace that is only to be read. Everything that would change a file is refused, whatever the path is and wherever it leads: where the whole machine is reachable, a link, a mount or another name of a file can lead back into the workspace from anywhere.
/// </summary>
/// <param name="inner">The files.</param>
internal sealed class ReadOnlyStore(IStore inner) : IStore, IStoreTransfer, IDiskBacked, IPathIdentity, IElsewhere
{
    /// <inheritdoc />
    public IAsyncEnumerable<StoreEntry> List(string directory, bool recursive = false, CancellationToken cancellation = default)
        => inner.List(directory, recursive, cancellation);

    /// <inheritdoc />
    public Task<Stream> Open(string path, StoreOpenMode mode, CancellationToken cancellation = default)
        => mode == StoreOpenMode.Read ? inner.Open(path, mode, cancellation) : throw Refusal(path);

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
    public Task<bool> IsFolder(string path, CancellationToken cancellation = default)
        => inner.IsFolder(path, cancellation);

    /// <inheritdoc />
    public Task<long> GetSize(string path, CancellationToken cancellation = default)
        => inner.GetSize(path, cancellation);

    /// <inheritdoc />
    public Task<bool> TryMoveTo(string from, IStore target, string to, CancellationToken cancellation = default)
        => throw Refusal(from);

    /// <inheritdoc />
    public Task<bool> TryCopyTo(string from, IStore target, string to, CancellationToken cancellation = default)
        => inner is IStoreTransfer transfer ? transfer.TryCopyTo(from, target, to, cancellation) : Task.FromResult(false);

    /// <inheritdoc />
    public DiskStore? Writable(string path)
        => throw Refusal(path);

    /// <inheritdoc />
    public (object? Holder, string Path) Identify(string path)
        => inner.IdentifyPath(path);

    /// <inheritdoc />
    public ElsewherePart? Locate(string path)
        => (inner as IElsewhere)?.Locate(path);

    private UnauthorizedAccessException Refusal(string path)
        => new($"'{path}' cannot be changed: this session can only read the workspace, and writes in {PromptStorageNames.Session} and {PromptStorageNames.Temp} alone.");
}

/// <summary>
/// Extends <see cref="IStore" /> with whether its workspace can be changed.
/// </summary>
internal static class ReadOnlyStoreExtensions
{
    extension(IStore store)
    {
        /// <summary>
        /// Gets a value indicating whether the workspace of the store is only to be read.
        /// </summary>
        public bool IsReadOnly => store is ReadOnlyStore or MountedStore { HasReadOnlyWorkspace: true };
    }
}
