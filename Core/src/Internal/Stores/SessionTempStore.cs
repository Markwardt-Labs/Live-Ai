namespace Markwardt.LiveAi;

/// <summary>
/// The temporary folder of the session as the AI's file tools see it: a sandbox on the folder, so that no link leads out of it, which makes the folder again for whatever writes into it (unless the application chose it), reads a missing one as empty and tells it what is used. Where the application chose the folder and its commands run elsewhere, what looks through, copies or deletes many files is done there.
/// </summary>
/// <param name="temp">The temporary folder of the session.</param>
/// <param name="name">The first part of a path in the folder as the AI writes it.</param>
/// <param name="program">Gives the program that works on the files where the commands run, or <see langword="null" /> when there is none.</param>
internal sealed class SessionTempStore(ISessionTemp temp, string? name = null, Func<IFileProgram?>? program = null) : IStore, IStoreTransfer, IDiskBacked, IPathIdentity, IElsewhere
{
    private readonly string name = name ?? PromptStorageNames.Temp;

    /// <inheritdoc />
    public IAsyncEnumerable<StoreEntry> List(string directory, bool recursive = false, CancellationToken cancellation = default)
    {
        if (recursive && Locate(directory) is { } part)
        {
            return ListThere(part, cancellation);
        }

        if (Disk() is { } disk)
        {
            return disk.List(directory, recursive, cancellation);
        }

        return directory.Length == 0 ? AsyncEnumerable.Empty<StoreEntry>() : throw new DirectoryNotFoundException($"The folder '{directory}' does not exist.");
    }

    /// <inheritdoc />
    public Task<Stream> Open(string path, StoreOpenMode mode, CancellationToken cancellation = default)
    {
        DiskStore disk = mode is StoreOpenMode.Read or StoreOpenMode.Open ? Found(path) : Made(path);
        temp.Touch(path);
        return disk.Open(path, mode, cancellation);
    }

    /// <inheritdoc />
    public Task CreateFolder(string path, CancellationToken cancellation = default)
    {
        DiskStore disk = Made(path);
        temp.Touch(path);
        return disk.CreateFolder(path, cancellation);
    }

    /// <inheritdoc />
    public Task Delete(string path, CancellationToken cancellation = default)
    {
        DiskStore disk = Found(path);
        return Locate(path) is { } part && Directory.Exists(disk.Full(path)) ? part.Program.Delete(part.Path, cancellation) : disk.Delete(path, cancellation);
    }

    /// <inheritdoc />
    public Task Move(string from, string to, CancellationToken cancellation = default)
    {
        DiskStore disk = Found(from);
        temp.Touch(from);
        temp.Touch(to);
        return disk.Move(from, to, cancellation);
    }

    /// <inheritdoc />
    public Task<bool> IsFolder(string path, CancellationToken cancellation = default)
        => Disk() is { } disk ? disk.IsFolder(path, cancellation) : Task.FromResult(path.Length == 0);

    /// <inheritdoc />
    public Task<long> GetSize(string path, CancellationToken cancellation = default)
    {
        if (Disk() is { } disk)
        {
            return disk.GetSize(path, cancellation);
        }

        return path.Length == 0 ? Task.FromResult(0L) : throw new FileNotFoundException($"'{path}' does not exist.");
    }

    /// <inheritdoc />
    public Task Copy(string from, string to, CancellationToken cancellation = default)
    {
        DiskStore disk = Found(from);
        temp.Touch(from);
        temp.Touch(to);
        return Locate(from) is { } source && Locate(to) is { } target ? source.Program.Copy(source.Path, target.Path, cancellation) : disk.Copy(from, to, cancellation);
    }

    /// <inheritdoc />
    public Task<bool> TryMoveTo(string from, IStore target, string to, CancellationToken cancellation = default)
    {
        DiskStore disk = Found(from);
        temp.Touch(from);
        return disk.TryMoveTo(from, target, to, cancellation);
    }

    /// <inheritdoc />
    public async Task<bool> TryCopyTo(string from, IStore target, string to, CancellationToken cancellation = default)
    {
        DiskStore disk = Found(from);
        temp.Touch(from);
        return await this.TryCopyThere(from, target, to, cancellation) || await disk.TryCopyTo(from, target, to, cancellation);
    }

    /// <inheritdoc />
    public ElsewherePart? Locate(string path)
        => temp.IsChosen && temp.Existing is not null && path.Resolved() is { } resolved && program?.Invoke() is { } there ? new ElsewherePart(there, resolved.Length == 0 ? name : $"{name}/{resolved}", []) : null;

    /// <inheritdoc />
    public DiskStore? Writable(string path)
    {
        DiskStore disk = Made(path);
        temp.Touch(path);
        return disk;
    }

    /// <inheritdoc />
    public (object? Holder, string Path) Identify(string path)
        => Disk()?.Identify(path) ?? (temp, path);

    private async IAsyncEnumerable<StoreEntry> ListThere(ElsewherePart part, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        foreach (StoreEntry entry in await part.Program.List(part.Path, cancellation))
        {
            yield return entry;
        }
    }

    private DiskStore? Disk()
        => temp.Existing is { } folder ? new DiskStore(folder, writesInPlace: false) : null;

    private DiskStore Found(string path)
        => Disk() ?? throw new FileNotFoundException($"'{path}' does not exist.");

    private DiskStore Made(string path)
        => temp.Make() is { } folder ? new DiskStore(folder, writesInPlace: false) : throw new IOException($"'{path}' cannot be written: there is no temporary folder.");
}
