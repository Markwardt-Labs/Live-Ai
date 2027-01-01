namespace Markwardt.LiveAi;

/// <summary>
/// Sees to it that a stored session is open once, across the sessions of this process and of others that use the same data folder.
/// </summary>
internal interface IPromptSessionLocks
{
    /// <summary>
    /// Takes the lock of a session. When a session of this process is just being closed, or its files are being worked on, this waits until that is over.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <param name="isBrief">Whether the lock is held only for work on the files of the session, which others wait for, and not for as long as the session is open.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The lock, which is disposed when the session is closed or the work is done.</returns>
    /// <exception cref="PromptException">The session is open.</exception>
    Task<IPromptSessionLock> Take(Guid id, bool isBrief = false, CancellationToken cancellation = default);

    /// <summary>
    /// Waits until a session that is just being closed in this process is closed, so that what is stored of it is complete. It does not wait for a session that stays open.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes when the session is closed, or at once.</returns>
    Task Settle(Guid id, CancellationToken cancellation = default);

    /// <summary>
    /// Finds the session that holds a lock taken from this object.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <returns>The open session, or <see langword="null" /> when it is not open, or was not opened through this object.</returns>
    IPromptSession? Find(Guid id);

    /// <summary>
    /// Lists the sessions that hold a lock taken from this object.
    /// </summary>
    /// <returns>The sessions that are open or just being closed.</returns>
    IReadOnlyList<IPromptSession> List();
}

/// <inheritdoc />
/// <param name="folder">The folder that holds one file for each session that is open, or <see langword="null" /> to only keep the sessions of this object apart.</param>
/// <param name="report">Receives what is worth a look about a session, or <see langword="null" /> to drop it.</param>
internal sealed class PromptSessionLocks(string? folder, Action<string, string>? report = null) : IPromptSessionLocks
{
    // Shared by the process, as another prompter with the same data folder has to wait for a session that this one is closing.
    private static readonly ConcurrentDictionary<string, PromptSessionLock> held = new();

    private readonly string prefix = folder ?? Guid.NewGuid().ToString("N");

    private readonly int attempts = 20;

    private readonly TimeSpan pause = TimeSpan.FromMilliseconds(10);

    /// <inheritdoc />
    public async Task<IPromptSessionLock> Take(Guid id, bool isBrief = false, CancellationToken cancellation = default)
    {
        string path = PathOf(id);
        PromptSessionLock taken = new(this, isBrief, given => held.TryRemove(new KeyValuePair<string, PromptSessionLock>(path, given))) { NeedsFile = folder is not null };

        while (held.GetOrAdd(path, taken) is { } other && other != taken)
        {
            if (!other.IsEnding)
            {
                throw PromptException.Open(id.ToString("N"));
            }

            await other.Released.WaitAsync(cancellation);
        }

        try
        {
            taken.File = await TakeFile(id, path, cancellation);
            return taken;
        }
        catch
        {
            taken.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public async Task Settle(Guid id, CancellationToken cancellation = default)
    {
        while (held.TryGetValue(PathOf(id), out PromptSessionLock? other) && other.IsEnding)
        {
            await other.Released.WaitAsync(cancellation);
        }
    }

    /// <inheritdoc />
    public IPromptSession? Find(Guid id)
        => held.TryGetValue(PathOf(id), out PromptSessionLock? other) && other.Owner == this ? other.Session : null;

    /// <inheritdoc />
    public IReadOnlyList<IPromptSession> List()
        => [.. held.Values.Where(taken => taken.Owner == this).Select(taken => taken.Session).OfType<IPromptSession>()];

    private async Task<IFileLock?> TakeFile(Guid id, string path, CancellationToken cancellation = default)
    {
        if (folder is null)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(folder);

            // Another process holds it for a moment to look whether the session was left behind.
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (FileLock.TryTake(path) is { } file)
                {
                    return file;
                }

                await Task.Delay(pause, cancellation);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Where no file can be made no session can be saved either, and one that can only be read is still worth opening.
            report?.Invoke(id.ToString("N"), $"The session cannot be locked against other processes ({exception.Message}).");
            return null;
        }

        throw PromptException.Open(id.ToString("N"));
    }

    private string PathOf(Guid id)
        => Path.Combine(prefix, id.ToString("N"));
}
