namespace Markwardt.LiveAi;

/// <summary>
/// The temporary folder of a session, outside the workspace, where the AI and the commands it runs put data that is wanted only for a while. It is made again whenever it is found missing, the top level files and folders in it that were not used for a while are removed, and it is removed with the session.
/// </summary>
internal interface ISessionTemp : IDisposable
{
    /// <summary>
    /// Gets the full path of the folder when it is there, which looking at it does not make, or <see langword="null" />.
    /// </summary>
    string? Existing { get; }

    /// <summary>
    /// Makes sure the folder is there.
    /// </summary>
    /// <returns>The full path of the folder, or <see langword="null" /> when there can be none: the session has ended, or neither the data folder nor the temporary folder of the system can be used.</returns>
    string? Make();

    /// <summary>
    /// Makes sure the folder is there and tells the sweep that a command is running, so nothing is removed until it ends, and everything in the folder counts as used when it does, because what a command reads cannot be seen. A command that cannot be given the folder is counted all the same.
    /// </summary>
    /// <returns>The hold, which is disposed when the command ends.</returns>
    ICommandHold Command();

    /// <summary>
    /// Notes that the top level entry of a path is used now.
    /// </summary>
    /// <param name="path">The path, relative to the folder and using <c>/</c>.</param>
    void Touch(string path);

    /// <summary>
    /// Looks at the top level entries, counts those that changed since the last look as used now and removes those that were not used for the retention, unless a command is running.
    /// </summary>
    void Sweep();
}

/// <inheritdoc />
/// <remarks>
/// The folder is <c>temp</c> in the session's folder of the data folder, which the lock of the pool beside it guards. When that lies inside the workspace, or cannot be used, it is in a folder of its own under the temporary folder of the system.
/// </remarks>
/// <param name="pool">The storage pool of the session, which gives its folder in the data folder, the clock, the retention and the timer of the sweep.</param>
/// <param name="workspace">Gives the full path of the workspace as it is now.</param>
/// <param name="shared">The folder under which the folders of sessions are made when the data folder cannot take them, or <see langword="null" /> for <see cref="SharedFolder" />.</param>
internal sealed class SessionTemp(IStoragePool pool, Func<string> workspace, string? shared = null) : ISessionTemp
{
    /// <summary>
    /// Gets the folder under the temporary folder of the system that takes the folders of sessions the data folder cannot take, one for each user of the machine.
    /// </summary>
    public static string SharedFolder => Path.Combine(Path.GetTempPath(), $"markwardt.liveai-{Environment.UserName}");

    /// <summary>
    /// Removes what sessions that ended without cleaning up left in a folder that is shared with them, when it is one only this user can reach.
    /// </summary>
    /// <param name="parent">The folder.</param>
    public static void ClearOrphans(string parent)
    {
        if (Directory.Exists(parent) && TryOwn(parent))
        {
            StoragePool.ClearOrphans(parent);
            PrivateFolder.ClearOrphans(parent);
        }
    }

    /// <summary>
    /// Makes a folder that only this user can reach, or makes one that is there so.
    /// </summary>
    /// <param name="path">The folder.</param>
    /// <returns>Whether it is one now, which it is not when it is a link or belongs to another user.</returns>
    public static bool TryOwn(string path)
    {
        try
        {
            if (new DirectoryInfo(path).LinkTarget is not null)
            {
                return false;
            }

            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                Directory.CreateDirectory(path, mode);
                // Only the owner can change the mode, so this fails for a folder another user made.
                File.SetUnixFileMode(path, mode);
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private readonly object gate = new();

    private readonly object scanning = new();

    private readonly Dictionary<string, Seen> seen = [];

    private readonly string name = "temp";

    private readonly int scanBudget = 2000;

    private readonly string fallbackParent = shared ?? SharedFolder;

    private string? folder;

    private string? primary;

    private string? fallback;

    private IFileLock? held;

    private int running;

    private bool reported;

    private bool disposed;

    /// <inheritdoc />
    public string? Existing
    {
        get
        {
            lock (gate)
            {
                return !disposed && folder is not null && Directory.Exists(folder) && new DirectoryInfo(folder).LinkTarget is null ? folder : null;
            }
        }
    }

    /// <inheritdoc />
    public string? Make()
    {
        lock (gate)
        {
            if (disposed)
            {
                return null;
            }

            string? made = FromData() ?? FromSystem();

            if (made is null)
            {
                return null;
            }

            if (made != folder)
            {
                folder = made;
                seen.Clear();
            }

            pool.Watch(Sweep);
            return folder;
        }
    }

    /// <inheritdoc />
    public ICommandHold Command()
    {
        lock (gate)
        {
            string? path = Make();
            running++;
            return new CommandHold(path, Release);
        }
    }

    /// <inheritdoc />
    public void Touch(string path)
    {
        string[] parts = (path.Resolved() ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            return;
        }

        lock (gate)
        {
            seen[parts[0]] = new Seen(seen.TryGetValue(parts[0], out Seen known) ? known.Signature : null, pool.Time.GetUtcNow());
        }
    }

    /// <inheritdoc />
    public void Sweep()
        => Scan(true);

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;

            try
            {
                if (primary is not null)
                {
                    Unlink(primary);

                    new DirectoryInfo(primary).Remove();
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                pool.Report($"The temporary folder '{primary}' could not be removed ({exception.Message}).");
            }

            try
            {
                if (fallback is not null && held is not null)
                {
                    StoragePool.Clear(fallback, held);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                pool.Report($"The temporary folder under '{fallback}' could not be removed ({exception.Message}).");
            }

            held?.Dispose();
            held = null;
        }
    }

    private string? FromData()
    {
        if (pool.Root is not { Length: > 0 } root || IsInWorkspace(root))
        {
            return null;
        }

        try
        {
            // A command may have left a file or a link in its place, which the folder is not to lead through.
            Unlink(Path.Combine(root, name));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return pool.Folder(name) is { } made ? primary = made : null;
    }

    private string? FromSystem()
    {
        try
        {
            if (!TryOwn(fallbackParent))
            {
                throw new IOException($"'{fallbackParent}' is not a folder of this user.");
            }

            if (fallback is null)
            {
                // What others left can be large, and the command that asks for the folder does not wait for it.
                _ = Task.Run(() => StoragePool.ClearOrphans(fallbackParent));
                string root = Path.Combine(fallbackParent, Guid.NewGuid().ToString("N"));

                // This also makes the folder, which would be taken for a leftover if it was there before its lock.
                held = StoragePool.Hold(root);
                fallback = root;
            }

            string made = Path.Combine(fallback, name);
            Unlink(made);
            return TryOwn(fallback) && TryOwn(made) ? made : throw new IOException($"'{made}' could not be made.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!reported)
            {
                reported = true;
                pool.Report($"There is no temporary folder for the session ({exception.Message}).");
            }

            return null;
        }
    }

    private bool IsInWorkspace(string path)
    {
        try
        {
            string inner = new DiskStore(Path.GetFullPath(path), false).Resolve(".");
            string outer = Path.TrimEndingDirectorySeparator(new DiskStore(Path.GetFullPath(workspace()), false).Resolve("."));
            return inner == outer || inner.StartsWith(Path.EndsInDirectorySeparator(outer) ? outer : outer + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private void Unlink(string path)
    {
        FileInfo info = new(path);

        if (info.LinkTarget is null && !File.Exists(path))
        {
            return;
        }

        if (OperatingSystem.IsWindows() && info.Attributes.HasFlag(FileAttributes.Directory))
        {
            Directory.Delete(path);
        }
        else
        {
            File.Delete(path);
        }
    }

    // Looking through the folder and deleting take a while with many files, so neither holds the lock that starting a command and a file tool need.
    private void Scan(bool remove)
    {
        lock (scanning)
        {
            string? path = Existing;

            if (path is null)
            {
                return;
            }

            DateTimeOffset now = pool.Time.GetUtcNow();
            Dictionary<string, string> found = [];

            try
            {
                foreach (string item in Directory.EnumerateFileSystemEntries(path).ToList())
                {
                    found[Path.GetFileName(item)] = Signature(item);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return;
            }

            foreach (DirectoryInfo unused in Settle(path, found, now, remove))
            {
                try
                {
                    unused.Remove();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    pool.Report($"What was unused in the temporary folder of the session could not be removed ({exception.Message}).");
                }
            }
        }
    }

    /// <summary>
    /// Notes what a look through the folder found, and takes what is unused out of it.
    /// </summary>
    /// <param name="path">The folder.</param>
    /// <param name="found">The entries of the folder with their signatures.</param>
    /// <param name="now">When the look began.</param>
    /// <param name="remove">Whether what is unused is taken out.</param>
    /// <returns>The folders that were taken out and are to be removed.</returns>
    private List<DirectoryInfo> Settle(string path, Dictionary<string, string> found, DateTimeOffset now, bool remove)
    {
        List<DirectoryInfo> unused = [];

        lock (gate)
        {
            if (disposed || folder != path)
            {
                return unused;
            }

            DateTimeOffset cutoff = now - pool.Settings.Retention;

            foreach ((string entry, string signature) in found)
            {
                if (!seen.TryGetValue(entry, out Seen known))
                {
                    seen[entry] = new Seen(signature, now);
                }
                else if (known.Signature is null)
                {
                    seen[entry] = known with { Signature = signature };
                }
                else if (known.Signature != signature)
                {
                    seen[entry] = new Seen(signature, now);
                }
                else if (remove && running == 0 && known.Used <= cutoff)
                {
                    TakeOut(path, entry, unused);
                    seen.Remove(entry);
                }
            }

            // One used since the look began is new.
            foreach (string gone in seen.Where(entry => !found.ContainsKey(entry.Key) && entry.Value.Used <= now).Select(entry => entry.Key).ToList())
            {
                seen.Remove(gone);
            }
        }

        return unused;
    }

    private void TakeOut(string path, string entry, List<DirectoryInfo> unused)
    {
        string item = Path.Combine(path, entry);

        try
        {
            if (Directory.Exists(item) && !new DirectoryInfo(item).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                unused.Add(new DirectoryInfo(item).Detach(Path.Combine(Path.GetDirectoryName(path)!, StoragePool.RemovedName)));
            }
            else
            {
                File.Delete(item);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            pool.Report($"'{item}' in the temporary folder of the session could not be removed ({exception.Message}).");
        }
    }

    private string Signature(string path)
    {
        long count = 0;
        long bytes = 0;
        long latest = 0;
        bool cut = false;

        try
        {
            FileSystemInfo top = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            List<FileSystemInfo> infos = [top];

            if (top is DirectoryInfo directory)
            {
                EnumerationOptions options = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                infos.AddRange(directory.EnumerateFileSystemInfos("*", options).Take(scanBudget + 1));
            }

            cut = infos.Count > scanBudget;

            foreach (FileSystemInfo info in infos.Take(scanBudget))
            {
                count++;
                latest = Math.Max(latest, info.LastWriteTimeUtc.Ticks);

                if (info is FileInfo file)
                {
                    bytes += file.Length;
                    latest = Math.Max(latest, file.LastAccessTimeUtc.Ticks);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }

        return $"{count}:{bytes}:{latest}:{cut}";
    }

    private void Release()
    {
        lock (gate)
        {
            running--;
            DateTimeOffset now = pool.Time.GetUtcNow();

            foreach (string entry in seen.Keys.ToList())
            {
                seen[entry] = seen[entry] with { Used = now };
            }
        }

        Scan(false);
    }

    private readonly record struct Seen(string? Signature, DateTimeOffset Used);
}
