namespace Markwardt.LiveAi;

/// <summary>
/// The files of the workspace where the application's commands may run on another machine: what looks through, moves or deletes many files is done there by a program, if the application put one there, and everything else on the folder as it is seen here.
/// </summary>
/// <param name="inner">The workspace as it is seen here.</param>
/// <param name="program">Gives the program there, or <see langword="null" /> when there is none and everything is done here.</param>
internal sealed class ElsewhereStore(DiskStore inner, Func<IFileProgram?> program) : IStore, IStoreTransfer, IDiskBacked, IPathIdentity, IElsewhere
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ElsewhereStore" /> class with the program the application names.
    /// </summary>
    /// <param name="inner">The workspace as it is seen here.</param>
    /// <param name="command">Gives the command line of the program, or <see langword="null" /> when there is none.</param>
    /// <param name="starter">Gives what starts it, or <see langword="null" /> to start it here.</param>
    /// <param name="variables">What the application sets or removes for it, or <see langword="null" /> for nothing.</param>
    public ElsewhereStore(DiskStore inner, Func<string?>? command, Func<IToolProcessStarter?>? starter, IReadOnlyDictionary<string, string?>? variables = null)
        : this(inner, () => command?.Invoke() is { } line ? new FileProgram(inner, line, starter, variables) : null)
    {
    }

    /// <inheritdoc />
    public IAsyncEnumerable<StoreEntry> List(string directory, bool recursive = false, CancellationToken cancellation = default)
        => recursive && Locate(directory) is { } part ? ListThere(part, cancellation) : inner.List(directory, recursive, cancellation);

    /// <inheritdoc />
    public Task<Stream> Open(string path, StoreOpenMode mode, CancellationToken cancellation = default)
        => inner.Open(path, mode, cancellation);

    /// <inheritdoc />
    public Task CreateFolder(string path, CancellationToken cancellation = default)
        => inner.CreateFolder(path, cancellation);

    /// <inheritdoc />
    public Task Delete(string path, CancellationToken cancellation = default)
    {
        string full = Path.TrimEndingDirectorySeparator(inner.Full(path));

        // A link that is seen as one here is removed here, since the way to it for the program could follow it.
        return Locate(path) is { } part && Directory.Exists(full) && new DirectoryInfo(full).LinkTarget is null ? part.Program.Delete(part.Path, cancellation) : inner.Delete(path, cancellation);
    }

    /// <inheritdoc />
    public Task Move(string from, string to, CancellationToken cancellation = default)
        => inner.Move(from, to, cancellation);

    /// <inheritdoc />
    public Task<bool> IsFolder(string path, CancellationToken cancellation = default)
        => inner.IsFolder(path, cancellation);

    /// <inheritdoc />
    public Task<long> GetSize(string path, CancellationToken cancellation = default)
        => inner.GetSize(path, cancellation);

    /// <inheritdoc />
    public Task Copy(string from, string to, CancellationToken cancellation = default)
        => Locate(from) is { } source && Locate(to) is { } target ? source.Program.Copy(source.Path, target.Path, cancellation) : inner.Copy(from, to, cancellation);

    /// <inheritdoc />
    public Task<bool> TryMoveTo(string from, IStore target, string to, CancellationToken cancellation = default)
        => inner.TryMoveTo(from, target, to, cancellation);

    /// <inheritdoc />
    public async Task<bool> TryCopyTo(string from, IStore target, string to, CancellationToken cancellation = default)
        => await this.TryCopyThere(from, target, to, cancellation) || await inner.TryCopyTo(from, target, to, cancellation);

    /// <inheritdoc />
    public DiskStore? Writable(string path)
        => inner.Writable(path);

    /// <inheritdoc />
    public (object? Holder, string Path) Identify(string path)
        => inner.Identify(path);

    /// <inheritdoc />
    public ElsewherePart? Locate(string path)
        => program() is { } there && inner.Holds(path) ? new ElsewherePart(there, Spelled(path), []) : null;

    // As it was written wherever the program understands that, since it is part of what the AI is told.
    private string Spelled(string path)
    {
        if (!Path.IsPathRooted(path) && path.Resolved() is { } resolved)
        {
            return resolved;
        }

        string full = inner.Full(path);
        return (inner.Names.Any(name => full == name || full.StartsWith(Path.EndsInDirectorySeparator(name) ? name : name + Path.DirectorySeparatorChar, StringComparison.Ordinal)) ? full : inner.Resolve(path)).Replace(Path.DirectorySeparatorChar, '/');
    }

    private async IAsyncEnumerable<StoreEntry> ListThere(ElsewherePart part, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        foreach (StoreEntry entry in await part.Program.List(part.Path, cancellation))
        {
            yield return entry;
        }
    }
}
