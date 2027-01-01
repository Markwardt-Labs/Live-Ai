namespace Markwardt.LiveAi;

/// <summary>
/// The storage of one session: the memory of the session storage, the folder on disk the files that do not fit move to, and the work in the background that moves them.
/// </summary>
internal interface IStoragePool : IAsyncDisposable
{
    /// <summary>
    /// Gets the lock that guards the state of every store of the pool and of every file in them.
    /// </summary>
    object Gate { get; }

    /// <summary>
    /// Gets or sets the settings the pool works with, which the session sets when a prompt starts.
    /// </summary>
    PromptStorageSettings Settings { get; set; }

    /// <summary>
    /// Gets the clock the pool and its stores work on.
    /// </summary>
    TimeProvider Time { get; }

    /// <summary>
    /// Gets the folder of the session on disk, or <see langword="null" /> when everything stays in memory.
    /// </summary>
    string? Root { get; }

    /// <summary>
    /// Gets how many bytes the files in memory take.
    /// </summary>
    long MemoryUsed { get; }

    /// <summary>
    /// Makes a store that shares the memory and the disk folder of the pool.
    /// </summary>
    /// <param name="name">The name of the store, which is the name of its folder on disk.</param>
    /// <returns>The store.</returns>
    IStore Create(string name);

    /// <summary>
    /// Gives the next sequence number, which orders files by how recently they were used. The caller holds <see cref="Gate" />.
    /// </summary>
    /// <returns>The number.</returns>
    long Use();

    /// <summary>
    /// Tells the pool that the files in memory take more or less bytes, and wakes the work in the background when they take too many. The caller holds <see cref="Gate" />.
    /// </summary>
    /// <param name="bytes">The change in bytes.</param>
    void Account(long bytes);

    /// <summary>
    /// Asks the work in the background to move a file read from disk back to memory, if it was read often enough and there is room. The caller holds <see cref="Gate" />.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="owner">The store that has the file.</param>
    void Promote(StoredFile file, TieredStore owner);

    /// <summary>
    /// Gives the folder of a store on disk, which is made, together with the lock on the folder of the session, when it is first asked for.
    /// </summary>
    /// <param name="name">The name of the store.</param>
    /// <returns>The folder, or <see langword="null" /> when the disk cannot be used: there is no folder to use, it is not writable, or another session holds it.</returns>
    string? Folder(string name);

    /// <summary>
    /// Reports something worth a look, such as files that could not be moved to disk.
    /// </summary>
    /// <param name="message">The message.</param>
    void Report(string message);

    /// <summary>
    /// Waits until the work in the background has nothing left to do, which a test uses to look at the state of the files.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes when the work is idle.</returns>
    Task Settle(CancellationToken cancellation = default);

    /// <summary>
    /// Adds work that runs regularly on the clock of the pool, such as removing what was not used for the retention, and starts the timer for it if it is not running yet.
    /// </summary>
    /// <param name="sweep">The work to run on every tick; adding the same work again changes nothing.</param>
    void Watch(Action sweep);
}

/// <inheritdoc />
/// <param name="time">The clock the pool and its stores work on.</param>
/// <param name="settings">The settings to start with.</param>
/// <param name="root">The folder of the session on disk (the files go in folders of their own below it), or <see langword="null" /> to keep everything in memory.</param>
/// <param name="report">Receives what is worth a look, or <see langword="null" /> to drop it.</param>
/// <param name="sessionFolder">A folder the application chose for the files of the session storage, in place of one below <paramref name="root" />, or <see langword="null" /> for none. It is neither made nor removed; only what the pool wrote there is.</param>
internal sealed class StoragePool(TimeProvider time, PromptStorageSettings settings, string? root, Action<string>? report = null, string? sessionFolder = null) : IStoragePool
{
    private static readonly string[] folderNames = ["session", "temp", RemovedName];

    /// <summary>
    /// Gets the name of the folder beside the stores that takes what is on its way to be removed.
    /// </summary>
    public static string RemovedName => "removed";

    /// <summary>
    /// Removes what the sessions that ended without cleaning up left in their folders in the data folder: the folders of the sessions whose lock is not held. A folder whose name is not that of a session, and anything in a session's folder other than its storage, is left alone.
    /// </summary>
    /// <param name="dataFolder">The data folder.</param>
    public static void ClearOrphans(string dataFolder)
    {
        if (!Directory.Exists(dataFolder))
        {
            return;
        }

        try
        {
            foreach (string folder in Directory.EnumerateDirectories(dataFolder))
            {
                string name = System.IO.Path.GetFileName(folder);

                if (name.Length == 32 && name.All(Uri.IsHexDigit))
                {
                    TryClear(folder);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What is left is tried again by the next one.
        }
    }

    /// <summary>
    /// Removes the storage of a session from its folder in the data folder, unless a live session holds it.
    /// </summary>
    /// <param name="folder">The folder of the session.</param>
    /// <returns><see langword="true" /> when the storage is gone or was never there, <see langword="false" /> when a live session holds it or it could not be removed.</returns>
    public static bool TryClear(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return true;
            }

            using IFileLock? guard = FileLock.TryTake(LockOf(folder));
            return guard is not null && Clear(folder, guard);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes the storage of a session from its folder for the one who holds the lock on it. The lock goes last, so that nobody takes the folder while something is still in it.
    /// </summary>
    /// <param name="folder">The folder of the session.</param>
    /// <param name="guard">The lock on the folder, which the caller still has to dispose.</param>
    /// <returns><see langword="true" />, as what cannot be removed throws.</returns>
    /// <exception cref="IOException">Something could not be removed.</exception>
    /// <exception cref="UnauthorizedAccessException">Something may not be removed.</exception>
    public static bool Clear(string folder, IFileLock guard)
    {
        foreach (string name in folderNames)
        {
            new DirectoryInfo(System.IO.Path.Combine(folder, name)).Remove();
        }

        guard.Remove();

        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }

        return true;
    }

    /// <summary>
    /// Makes the folder of a session for its owner only and takes the lock on it.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The lock.</returns>
    /// <exception cref="IOException">The folder cannot be made, or another session holds it.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be made or used.</exception>
    public static IFileLock Hold(string folder)
    {
        int attempts = 20;

        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                MakeFolder(folder);

                if (FileLock.TryTake(LockOf(folder)) is { } taken)
                {
                    return taken;
                }
            }
            catch (IOException) when (attempt < attempts)
            {
                // Another session that looks for what ended sessions left removed the folder while it was being made or before it was locked.
            }

            Thread.Sleep(10);
        }

        throw new IOException($"Another session holds '{folder}'.");
    }

    private static string LockOf(string folder)
        => System.IO.Path.Combine(folder, "live");

    private static void MakeFolder(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void Remove(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private readonly object gate = new();

    private readonly object disk = new();

    private readonly List<TieredStore> stores = [];

    private readonly Queue<(StoredFile File, TieredStore Owner)> promotions = new();

    private readonly Channel<bool> signals = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private readonly CancellationTokenSource stopping = new();

    private readonly TimeSpan residency = TimeSpan.FromSeconds(10);

    private readonly TimeSpan retry = TimeSpan.FromMinutes(1);

    private PromptStorageSettings current = settings;

    private readonly List<Action> sweeps = [];

    private Task? worker;

    private ITimer? sweeper;

    private IFileLock? held;

    private Task clearing = Task.CompletedTask;

    private long memoryUsed;

    private long sequence;

    private bool diskFailed;

    private bool sessionMissed;

    private bool disposed;

    private volatile bool pending;

    private volatile bool busy;

    private DateTimeOffset retryAfter = DateTimeOffset.MinValue;

    /// <inheritdoc />
    public object Gate => gate;

    /// <inheritdoc />
    public TimeProvider Time => time;

    /// <inheritdoc />
    public string? Root => root;

    /// <inheritdoc />
    public long MemoryUsed
    {
        get
        {
            lock (gate)
            {
                return memoryUsed;
            }
        }
    }

    /// <inheritdoc />
    public PromptStorageSettings Settings
    {
        get
        {
            lock (gate)
            {
                return current;
            }
        }

        set
        {
            lock (gate)
            {
                current = value;
                retryAfter = DateTimeOffset.MinValue;
                sweeper?.Change(Interval(), Interval());
                Wake();
            }
        }
    }

    /// <inheritdoc />
    public IStore Create(string name)
    {
        TieredStore store = new(this, name);

        lock (gate)
        {
            stores.Add(store);
        }

        return store;
    }

    /// <inheritdoc />
    public long Use()
        => ++sequence;

    /// <inheritdoc />
    public void Account(long bytes)
    {
        memoryUsed += bytes;

        if (memoryUsed > current.MemoryLimit)
        {
            Wake();
        }
    }

    /// <inheritdoc />
    public void Promote(StoredFile file, TieredStore owner)
    {
        if (file.Hits < 2 || file.Queued || file.Moving || file.Length > int.MaxValue || time.GetUtcNow() - file.TierAt < residency)
        {
            return;
        }

        file.Queued = true;
        promotions.Enqueue((file, owner));
        Wake();
    }

    /// <inheritdoc />
    public string? Folder(string name)
    {
        lock (disk)
        {
            if (disposed)
            {
                return null;
            }

            if (sessionFolder is not null && name == "session")
            {
                return Chosen(sessionFolder);
            }

            if (root is null || diskFailed)
            {
                return null;
            }

            try
            {
                if (held is null)
                {
                    Prepare();
                }

                string folder = System.IO.Path.Combine(root, name);
                MakeFolder(folder);
                return folder;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                diskFailed = true;
                Report($"The disk folder of the session's storage cannot be used ({exception.Message}), so files stay in memory and the temporary folder of the session is made elsewhere.");
                return null;
            }
        }
    }

    /// <inheritdoc />
    public void Report(string message)
        => report?.Invoke(message);

    /// <inheritdoc />
    public async Task Settle(CancellationToken cancellation = default)
    {
        while (pending || busy)
        {
            await Task.Delay(2, cancellation);
        }
    }

    /// <inheritdoc />
    public void Watch(Action sweep)
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            if (!sweeps.Contains(sweep))
            {
                sweeps.Add(sweep);
            }

            sweeper ??= time.CreateTimer(_ => Sweep(), null, Interval(), Interval());
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            sweeper?.Dispose();
            sweeper = null;
            sweeps.Clear();
        }

        await stopping.CancelAsync();
        signals.Writer.TryComplete();

        if (worker is not null)
        {
            try
            {
                await worker;
            }
            catch (OperationCanceledException)
            {
            }
        }

        Task cleared;

        lock (disk)
        {
            cleared = clearing;
        }

        await cleared;
        List<string> garbage = [];

        lock (gate)
        {
            foreach (TieredStore store in stores)
            {
                store.Clear(garbage);
            }

            memoryUsed = 0;
            promotions.Clear();
        }

        lock (disk)
        {
            if (sessionFolder is not null)
            {
                foreach (string path in garbage.Where(path => System.IO.Path.GetDirectoryName(path) == sessionFolder))
                {
                    Remove(path);
                }
            }

            if (held is not null)
            {
                try
                {
                    Clear(root!, held);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Report($"The storage of the session could not be removed ({exception.Message}).");
                }

                held.Dispose();
                held = null;
            }
            else if (root is not null)
            {
                TryClear(root);
            }
        }

        stopping.Dispose();
    }

    private string? Chosen(string folder)
    {
        if (Directory.Exists(folder) && new DirectoryInfo(folder).LinkTarget is null)
        {
            return folder;
        }

        if (!sessionMissed)
        {
            sessionMissed = true;
            Report($"The folder '{folder}' chosen for the session storage is gone, so files stay in memory.");
        }

        return null;
    }

    private TimeSpan Interval()
        => TimeSpan.FromTicks(Math.Clamp(current.Retention.Ticks / 4, TimeSpan.FromSeconds(1).Ticks, TimeSpan.FromMinutes(1).Ticks));

    private void Sweep()
    {
        try
        {
            Action[] work;

            lock (gate)
            {
                work = [.. sweeps];
            }

            foreach (Action sweep in work)
            {
                sweep();
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Report($"Removing unused temporary files failed: {exception.Message}");
        }
    }

    private void Prepare()
    {
        IFileLock taken = Hold(root!);

        try
        {
            string removed = System.IO.Path.Combine(root!, RemovedName);

            foreach (string stale in folderNames.Where(name => name != RemovedName).Select(name => System.IO.Path.Combine(root!, name)).Where(Directory.Exists))
            {
                new DirectoryInfo(stale).Detach(removed);
            }

            // What a session that crashed left can be large, and nobody has to wait for it.
            clearing = Task.Run(() => Forget(removed));
            held = taken;
        }
        catch
        {
            taken.Dispose();
            throw;
        }
    }

    private void Forget(string folder)
    {
        try
        {
            new DirectoryInfo(folder).Remove();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Report($"What an earlier session left could not be removed ({exception.Message}).");
        }
    }

    private void Wake()
    {
        if (disposed)
        {
            return;
        }

        pending = true;
        worker ??= Task.Run(() => Work(stopping.Token), CancellationToken.None);
        signals.Writer.TryWrite(true);
    }

    private async Task Work(CancellationToken cancellation)
    {
        try
        {
            while (await signals.Reader.WaitToReadAsync(cancellation))
            {
                signals.Reader.TryRead(out _);
                busy = true;
                pending = false;

                try
                {
                    await Rebalance(cancellation);
                    await Promotions(cancellation);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    Report($"Moving files between memory and disk failed: {exception.Message}");
                }
                finally
                {
                    busy = false;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task Rebalance(CancellationToken cancellation)
    {
        while (true)
        {
            StoredFile? victim = null;
            TieredStore? owner = null;
            byte[]? bytes = null;

            lock (gate)
            {
                if (!disposed && memoryUsed > current.MemoryLimit && time.GetUtcNow() >= retryAfter)
                {
                    foreach (TieredStore store in stores)
                    {
                        if (store.Coldest() is { } found && (victim is null || found.Used < victim.Used))
                        {
                            victim = found;
                            owner = store;
                        }
                    }

                    if (victim is not null)
                    {
                        victim.Moving = true;
                        bytes = victim.Memory;
                    }
                }
            }

            if (victim is null || owner is null || bytes is null)
            {
                return;
            }

            await Demote(victim, owner, bytes, cancellation);
        }
    }

    private async Task Demote(StoredFile file, TieredStore owner, byte[] bytes, CancellationToken cancellation)
    {
        string? folder = Folder(owner.Name);
        string? target = folder is null ? null : System.IO.Path.Combine(folder, $"{Guid.NewGuid():N}.bin");
        bool written = false;

        if (target is not null)
        {
            try
            {
                await File.WriteAllBytesAsync(target, bytes, cancellation);
                written = true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Report($"A file could not be moved to disk ({exception.Message}), so it stays in memory.");
                Remove(target);
            }
        }

        bool kept = false;

        lock (gate)
        {
            file.Moving = false;

            if (!written)
            {
                retryAfter = time.GetUtcNow() + (folder is null ? TimeSpan.FromDays(3650) : retry);
            }
            else if (ReferenceEquals(file.Memory, bytes) && file.DiskPath is null)
            {
                file.Memory = null;
                file.DiskPath = target;
                file.TierAt = time.GetUtcNow();
                file.Hits = 0;
                Account(-file.Length);
                kept = true;
            }
        }

        if (written && !kept)
        {
            Remove(target!);
        }
    }

    private async Task Promotions(CancellationToken cancellation)
    {
        while (true)
        {
            StoredFile? file = null;
            string? from = null;

            lock (gate)
            {
                while (file is null && promotions.Count > 0)
                {
                    (StoredFile candidate, _) = promotions.Dequeue();
                    candidate.Queued = false;

                    if (candidate.DiskPath is not null && !candidate.Moving && memoryUsed + candidate.Length <= current.MemoryLimit / 4 * 3 && time.GetUtcNow() - candidate.TierAt >= residency)
                    {
                        candidate.Moving = true;
                        file = candidate;
                        from = candidate.DiskPath;
                    }
                }
            }

            if (file is null || from is null)
            {
                return;
            }

            byte[]? bytes = null;

            try
            {
                bytes = await File.ReadAllBytesAsync(from, cancellation);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            bool moved = false;

            lock (gate)
            {
                file.Moving = false;

                if (bytes is not null && file.Memory is null && file.DiskPath == from)
                {
                    file.Memory = bytes;
                    file.DiskPath = null;
                    file.TierAt = time.GetUtcNow();
                    file.Hits = 0;
                    Account(file.Length);
                    moved = true;
                }
            }

            if (moved)
            {
                Remove(from);
            }
        }
    }
}
