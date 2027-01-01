namespace Markwardt.LiveAi;

/// <summary>
/// A folder that only this user can reach, for what a tool is handed as files at its start or with a prompt, such as instructions and the definitions of servers, which can hold secrets. It is outside the temporary folder of the AI, is made with the first file and is removed when it is disposed; what a crash leaves is removed later.
/// </summary>
internal interface IPrivateFolder : IDisposable
{
    /// <summary>
    /// Gets the full path of the folder, or <see langword="null" /> while there is none.
    /// </summary>
    string? Path { get; }

    /// <summary>
    /// Writes a text file.
    /// </summary>
    /// <param name="name">The name of the file.</param>
    /// <param name="content">The text.</param>
    /// <returns>The full path of the file.</returns>
    /// <exception cref="PromptException">The folder cannot be made or written.</exception>
    string Write(string name, string content);

    /// <summary>
    /// Writes a file.
    /// </summary>
    /// <param name="name">The name of the file.</param>
    /// <param name="content">The content.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>The full path of the file.</returns>
    /// <exception cref="PromptException">The folder cannot be made or written.</exception>
    Task<string> Write(string name, ReadOnlyMemory<byte> content, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <remarks>The folder holds a file that is kept locked for as long as the folder is in use, which tells it from one that was left behind. A folder that was disposed is made anew by the next write.</remarks>
/// <param name="shared">The folder of this user to make it below, or <see langword="null" /> for <see cref="SessionTemp.SharedFolder" />.</param>
/// <param name="name">The name of the folder, for a tool that tells the AI the paths of its files, which would look changed under another one, or <see langword="null" /> for one of its own. A name that is in use gives a folder of its own too.</param>
internal sealed class PrivateFolder(string? shared = null, string? name = null) : IPrivateFolder
{
    private static readonly string container = "private";

    private static readonly string guard = "live";

    // How long a folder without its lock may still be one that is just being made.
    private static readonly TimeSpan making = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Removes the folders that nobody holds any more.
    /// </summary>
    /// <param name="shared">The folder they were made below, which is one only this user can reach.</param>
    public static void ClearOrphans(string shared)
    {
        string parent = System.IO.Path.Combine(shared, container);

        if (!Directory.Exists(parent))
        {
            return;
        }

        foreach (string folder in Directory.EnumerateDirectories(parent))
        {
            string file = System.IO.Path.Combine(folder, guard);

            try
            {
                if (!File.Exists(file) && DateTime.UtcNow - Directory.GetCreationTimeUtc(folder) < making)
                {
                    continue;
                }

                using IFileLock? free = FileLock.TryTake(file);

                if (free is not null)
                {
                    Clear(folder, free);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // It is in use, or cannot be removed, which the next sweep tries again.
            }
        }
    }

    // The lock goes last and is held until then, so that a folder that is taken again meanwhile stays.
    private static void Clear(string folder, IFileLock held)
    {
        foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos().Where(entry => entry.Name != guard).ToList())
        {
            if (entry is DirectoryInfo inner && inner.LinkTarget is null)
            {
                inner.Delete(true);
            }
            else
            {
                entry.Delete();
            }
        }

        held.Remove();
        Directory.Delete(folder);
    }

    private readonly object gate = new();

    private IFileLock? held;

    /// <inheritdoc />
    public string? Path { get; private set; }

    /// <inheritdoc />
    public string Write(string name, string content)
    {
        try
        {
            string path = System.IO.Path.Combine(Make(), name);
            using StreamWriter writer = new(Create(path));
            writer.Write(content);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Failed(exception);
        }
    }

    /// <inheritdoc />
    public async Task<string> Write(string name, ReadOnlyMemory<byte> content, CancellationToken cancellation = default)
    {
        try
        {
            string path = System.IO.Path.Combine(Make(), name);
            await using FileStream stream = Create(path);
            await stream.WriteAsync(content, cancellation);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Failed(exception);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            if (Path is not { } folder)
            {
                return;
            }

            Path = null;

            try
            {
                Clear(folder, held!);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Without its lock it is removed by the next sweep.
            }
            finally
            {
                held?.Dispose();
                held = null;
            }
        }
    }

    private string Make()
    {
        lock (gate)
        {
            if (Path is not null)
            {
                return Path;
            }

            string root = shared ?? SessionTemp.SharedFolder;
            string parent = System.IO.Path.Combine(root, container);

            if (!SessionTemp.TryOwn(root) || !SessionTemp.TryOwn(parent))
            {
                throw new IOException($"'{parent}' could not be made as a folder of this user alone");
            }

            Path = name is null ? null : Take(System.IO.Path.Combine(parent, name));

            // A sweep can hold the lock of a new folder for a moment, to see whether somebody else does.
            for (int attempt = 0; Path is null && attempt < 100; attempt++)
            {
                Path = Take(System.IO.Path.Combine(parent, Guid.NewGuid().ToString("N")));
            }

            return Path ?? throw new IOException($"No folder could be made in '{parent}'");
        }
    }

    private string? Take(string folder)
    {
        if (!SessionTemp.TryOwn(folder))
        {
            return null;
        }

        string file = System.IO.Path.Combine(folder, guard);
        IFileLock? taken = null;

        try
        {
            taken = FileLock.TryTake(file);

            if (taken is not null)
            {
                foreach (string left in Directory.EnumerateFiles(folder).Where(path => path != file))
                {
                    File.Delete(left);
                }

                held = taken;
                return folder;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A sweep, or the holder before, removed the folder between the two steps.
        }

        taken?.Dispose();
        return null;
    }

    private FileStream Create(string path)
    {
        FileStreamOptions options = new() { Mode = FileMode.Create, Access = FileAccess.Write, Options = FileOptions.Asynchronous };

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new FileStream(path, options);
    }

    private PromptException Failed(Exception exception)
        => new($"The files the AI's tool is given could not be written: {exception.Message}", exception);
}
