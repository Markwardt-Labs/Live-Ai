namespace Markwardt.LiveAi;

/// <summary>
/// Does one piece of work on the files of a folder for the library, which is at the other end of a channel.
/// </summary>
internal interface IFileServer
{
    /// <summary>
    /// Greets, takes one request and answers it. The work stops when the other side closes its end before that.
    /// </summary>
    /// <param name="channel">The channel to the library.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>Whether the request was answered, also when the answer is that the work failed.</returns>
    Task<bool> Run(IFileChannel channel, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="folder">The workspace.</param>
/// <param name="scanner">Looks through the files, or <see langword="null" /> for the default.</param>
/// <param name="temp">The temporary folder of the session as it is here, or <see langword="null" /> when the program was given none.</param>
internal sealed class FileServer(string folder, IFileScanner? scanner = null, string? temp = null) : IFileServer
{
    private readonly IFileScanner scanner = scanner ?? new FileScanner();

    private readonly int requestLimit = 16 * 1024 * 1024;

    /// <inheritdoc />
    public async Task<bool> Run(IFileChannel channel, CancellationToken cancellation = default)
    {
        using CancellationTokenSource ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);

        try
        {
            await channel.Send(FileGreeting.Current, FileJson.Default.FileGreeting, ending.Token);
            FileRequest request = await channel.Receive(FileJson.Default.FileRequest, requestLimit, ending.Token);
            _ = Watch(channel, ending);
            FileAnswer answer = await Answer(request, ending.Token);
            await channel.Send(answer, FileJson.Default.FileAnswer, ending.Token);
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or OperationCanceledException)
        {
            return false;
        }
    }

    // Nothing comes after the request but the end of the input, by which the library says that it no longer waits.
    private async Task Watch(IFileChannel channel, CancellationTokenSource ending)
    {
        try
        {
            await channel.Receive(FileJson.Default.FileRequest, requestLimit, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException)
        {
        }

        try
        {
            await ending.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task<FileAnswer> Answer(FileRequest request, CancellationToken cancellation = default)
    {
        try
        {
            DiskStore workspace = new(folder, request.IsSandboxed, request.Folders);
            DiskStore? temporary = request.Temp is null ? null : Temporary();
            IStore store = temporary is null ? workspace : new NamedFolderStore(request.Temp!, temporary, workspace);

            switch (request.Kind)
            {
                case FileRequestKind.Find:
                    return new FileAnswer { Paths = await scanner.Find(store, request.Pattern ?? string.Empty, request.Path, request.Without, cancellation) };
                case FileRequestKind.Search:
                    return new FileAnswer { Matches = await scanner.Search(store, request.Pattern ?? string.Empty, request.Path, request.Glob, request.IgnoreCase, request.Without, request.IncludesIgnored, cancellation) };
                case FileRequestKind.List:
                    return new FileAnswer { Entries = await store.List(request.Path, true, cancellation).ToListAsync(cancellation) };
                case FileRequestKind.Delete:
                    (DiskStore holder, string deleted) = Route(request.Path, request.Temp, workspace, temporary);
                    await holder.Delete(deleted, cancellation);
                    return new FileAnswer();
                case FileRequestKind.Clear:
                    Clear(request.Names ?? [], cancellation);
                    return new FileAnswer();
                default:
                    (DiskStore source, string from) = Route(request.Path, request.Temp, workspace, temporary);
                    (DiskStore target, string to) = Route(request.To ?? string.Empty, request.Temp, workspace, temporary);
                    await source.TryCopyTo(from, target, to, cancellation);
                    return new FileAnswer();
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new FileAnswer { Failure = FileFailure.From(exception) };
        }
    }

    // Each goes, also when another cannot. A link is removed without what it leads to, which only here can be told from a folder.
    private void Clear(IReadOnlyList<string> names, CancellationToken cancellation = default)
    {
        string root = Temporary().Folder;
        List<string> failures = [];

        foreach (string name in names)
        {
            cancellation.ThrowIfCancellationRequested();

            if (name is "" or "." or ".." || Path.GetFileName(name) != name)
            {
                throw new ArgumentException($"'{name}' is not the name of an entry.");
            }

            string path = Path.Combine(root, name);

            try
            {
                if (new FileInfo(path).LinkTarget is null && Directory.Exists(path))
                {
                    new DirectoryInfo(path).Remove();
                }
                else
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                failures.Add(exception.Message);
            }
        }

        if (failures.Count > 0)
        {
            throw new IOException(string.Join(' ', failures));
        }
    }

    private DiskStore Temporary()
        => temp is not null && Directory.Exists(temp) ? new DiskStore(Path.GetFullPath(temp), writesInPlace: false) : throw new IOException(temp is null ? "The program that works on the files where the commands run was not told where the temporary folder is: LIVEAI_TEMP is not set for it." : $"The temporary folder '{temp}' that LIVEAI_TEMP names is not there for the program that works on the files where the commands run.");

    private (DiskStore Store, string Path) Route(string path, string? name, DiskStore workspace, DiskStore? temporary)
    {
        if (name is not null && temporary is not null && (path == name || path.StartsWith(name + "/", StringComparison.Ordinal)))
        {
            return (temporary, path.Length == name.Length ? "." : path[(name.Length + 1)..]);
        }

        return (workspace, path);
    }
}
