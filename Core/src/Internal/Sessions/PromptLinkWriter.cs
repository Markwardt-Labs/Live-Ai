namespace Markwardt.LiveAi;

/// <summary>
/// Holds what is known of a session and keeps the part of it that is stored in step with the session's file. One write runs at a time, so an older state never lands on a newer one, and each takes the settings as they are when it begins.
/// </summary>
internal interface IPromptLinkWriter
{
    /// <summary>
    /// Gets the record as it is now.
    /// </summary>
    PromptSessionRecord Current { get; }

    /// <summary>
    /// Reads the record together with what <see cref="Replace" /> changes along with it.
    /// </summary>
    /// <param name="read">Reads both, without waiting for anything.</param>
    /// <returns>What was read.</returns>
    TResult Read<TResult>(Func<PromptSessionRecord, TResult> read);

    /// <summary>
    /// Changes the record without storing it.
    /// </summary>
    /// <param name="change">Makes the changed record, without waiting for anything.</param>
    /// <returns>The changed record.</returns>
    PromptSessionRecord Update(Func<PromptSessionRecord, PromptSessionRecord> change);

    /// <summary>
    /// Stores the record in the background when it differs from the file. Requests made meanwhile are met by one write. A file that is gone is not made again.
    /// </summary>
    void Request();

    /// <summary>
    /// Stores the record when it differs from the file. A write that fails is logged and made up for by the next one, since no work of the AI is to be lost over it.
    /// </summary>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes when the record is stored or that has failed.</returns>
    Task Write(CancellationToken cancellation = default);

    /// <summary>
    /// Stores another record and then makes it the current one, except for what is noted of the background tasks and the end of the latest work, which stays as it is by then. When it cannot be stored nothing changes.
    /// </summary>
    /// <param name="next">The record.</param>
    /// <param name="along">Changes what belongs to the record in the same moment, without waiting for anything, or <see langword="null" /> for nothing.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes when the record is the current one.</returns>
    Task Replace(PromptSessionRecord next, Action? along = null, CancellationToken cancellation = default);

    /// <summary>
    /// Takes no more requests, waits for the ones that were made and stores what is left to store.
    /// </summary>
    /// <returns>A task that completes when nothing is written any more.</returns>
    Task Close();
}

/// <inheritdoc />
internal sealed class PromptLinkWriter : IPromptLinkWriter
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptLinkWriter" /> class.
    /// </summary>
    /// <param name="stored">The record as it is stored.</param>
    /// <param name="current">The record to begin with.</param>
    /// <param name="store">Keeps the file.</param>
    /// <param name="settings">Gives the settings of the session as they are now, without waiting for anything.</param>
    /// <param name="report">Is told of a write that failed.</param>
    public PromptLinkWriter(PromptSessionRecord stored, PromptSessionRecord current, IPromptSessionStore store, Func<PromptSessionSettingsSnapshot> settings, Action<string> report)
    {
        this.stored = stored;
        this.current = current;
        this.store = store;
        this.settings = settings;
        this.report = report;
    }

    private readonly IPromptSessionStore store;

    private readonly Func<PromptSessionSettingsSnapshot> settings;

    private readonly Action<string> report;

    private readonly object gate = new();

    private readonly SemaphoreSlim writing = new(1, 1);

    private PromptSessionRecord current;

    // Only touched by whoever is writing.
    private PromptSessionRecord stored;

    private Task requested = Task.CompletedTask;

    private bool isRequested;

    private bool isClosed;

    /// <inheritdoc />
    public PromptSessionRecord Current => Read(record => record);

    /// <inheritdoc />
    public TResult Read<TResult>(Func<PromptSessionRecord, TResult> read)
    {
        lock (gate)
        {
            return read(current);
        }
    }

    /// <inheritdoc />
    public PromptSessionRecord Update(Func<PromptSessionRecord, PromptSessionRecord> change)
    {
        lock (gate)
        {
            return current = change(current);
        }
    }

    /// <inheritdoc />
    public void Request()
    {
        lock (gate)
        {
            if (!isRequested && !isClosed)
            {
                isRequested = true;
                Task before = requested;
                requested = Task.Run(() => WriteRequested(before), CancellationToken.None);
            }
        }
    }

    /// <inheritdoc />
    public Task Write(CancellationToken cancellation = default)
        => Write(false, cancellation);

    /// <inheritdoc />
    public async Task Replace(PromptSessionRecord next, Action? along = null, CancellationToken cancellation = default)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            await store.Save(next.ToLink(), cancellation);
            stored = next;

            lock (gate)
            {
                current = next with { Tasks = current.Tasks, EndedBecause = current.EndedBecause };
                along?.Invoke();
            }
        }
        finally
        {
            writing.Release();
        }
    }

    /// <inheritdoc />
    public async Task Close()
    {
        Task last;

        lock (gate)
        {
            isClosed = true;
            last = requested;
        }

        await last.ContinueWith(static _ => { }, CancellationToken.None);
        await Write(true);
    }

    private async Task WriteRequested(Task before)
    {
        await before.ContinueWith(static _ => { }, CancellationToken.None);

        lock (gate)
        {
            isRequested = false;
        }

        await Write(true);
    }

    private async Task Write(bool onlyExisting, CancellationToken cancellation = default)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            PromptSessionRecord written = Update(record => settings().ApplyTo(record));

            if (written.SameStored(stored) || (onlyExisting && await store.Find(written.Id, cancellation) is null))
            {
                return;
            }

            await store.Save(written.ToLink(), cancellation);
            stored = written;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PromptException)
        {
            report($"The session could not be stored, which is tried again later: {exception.Message}");
        }
        finally
        {
            writing.Release();
        }
    }
}
