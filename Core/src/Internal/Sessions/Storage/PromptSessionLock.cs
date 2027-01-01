namespace Markwardt.LiveAi;

/// <summary>
/// The lock of a session that is open, or whose files are being worked on.
/// </summary>
internal interface IPromptSessionLock : IDisposable
{
    /// <summary>
    /// Gets or sets the session that holds the lock, or <see langword="null" /> while there is none.
    /// </summary>
    IPromptSession? Session { get; set; }

    /// <summary>
    /// Gets a value indicating whether other processes are kept out too, which they are not where no lock file can be made.
    /// </summary>
    bool IsComplete { get; }

    /// <summary>
    /// Tells those who want the lock that the session is being closed, so that they wait for it instead of failing.
    /// </summary>
    void End();
}

/// <inheritdoc />
/// <param name="owner">The object the lock was taken from.</param>
/// <param name="isBrief">Whether the lock is only held for a moment.</param>
/// <param name="release">Takes the lock out of the ones that are held.</param>
internal sealed class PromptSessionLock(IPromptSessionLocks owner, bool isBrief, Action<PromptSessionLock> release) : IPromptSessionLock
{
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private volatile bool ending = isBrief;

    private int disposed;

    /// <summary>
    /// Gets the object the lock was taken from.
    /// </summary>
    public IPromptSessionLocks Owner => owner;

    /// <summary>
    /// Gets or sets the file that keeps other processes out, or <see langword="null" /> for none.
    /// </summary>
    public IFileLock? File { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether there is a folder for lock files, without which there are no other processes to keep out.
    /// </summary>
    public bool NeedsFile { get; set; }

    /// <summary>
    /// Gets a value indicating whether the lock is let go soon.
    /// </summary>
    public bool IsEnding => ending;

    /// <summary>
    /// Gets a task that completes when the lock was let go.
    /// </summary>
    public Task Released => released.Task;

    /// <inheritdoc />
    public IPromptSession? Session { get; set; }

    /// <inheritdoc />
    public bool IsComplete => File is not null || !NeedsFile;

    /// <inheritdoc />
    public void End()
        => ending = true;

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 1)
        {
            return;
        }

        try
        {
            File?.Remove();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file that stays is taken again by the next one to open the session.
        }
        finally
        {
            File?.Dispose();
            release(this);
            released.TrySetResult();
        }
    }
}
