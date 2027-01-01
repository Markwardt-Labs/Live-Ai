namespace Markwardt.LiveAi;

/// <summary>
/// Counts work that goes on beside something else, so that its end can be waited for.
/// </summary>
internal interface IPending
{
    /// <summary>
    /// Notes that a piece of work begins.
    /// </summary>
    /// <returns>Notes its end when disposed.</returns>
    IDisposable Begin();

    /// <summary>
    /// Waits until the work that has begun so far has ended.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes when it has.</returns>
    Task Ended(CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class Pending : IPending
{
    private readonly object gate = new();

    private readonly HashSet<Work> running = [];

    /// <inheritdoc />
    public IDisposable Begin()
    {
        Work work = new(this);

        lock (gate)
        {
            running.Add(work);
        }

        return work;
    }

    /// <inheritdoc />
    public async Task Ended(CancellationToken cancellation = default)
    {
        Task ended;

        lock (gate)
        {
            ended = Task.WhenAll(running.Select(work => work.Ended));
        }

        await ended.WaitAsync(cancellation);
    }

    private sealed class Work(Pending owner) : IDisposable
    {
        private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Ended => ended.Task;

        public void Dispose()
        {
            lock (owner.gate)
            {
                owner.running.Remove(this);
            }

            ended.TrySetResult();
        }
    }
}
