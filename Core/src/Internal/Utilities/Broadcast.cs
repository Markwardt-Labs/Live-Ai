namespace Markwardt.LiveAi;

/// <summary>
/// Sends values to everyone who is watching, until it ends. Every watcher has a queue and a task of its own, so the watchers are called in order but never by the thread that publishes and never under a lock: a watcher that is slow, blocks or calls back into the publisher cannot stall or deadlock it. One that throws is still given everything that follows.
/// </summary>
/// <typeparam name="T">The type of the values.</typeparam>
internal interface IBroadcast<T>
{
    /// <summary>
    /// Calls a watcher with everything that is published from now on.
    /// </summary>
    /// <param name="watcher">What is called with each value.</param>
    /// <returns>Ends the calls when disposed.</returns>
    IDisposable Watch(Action<T> watcher);

    /// <summary>
    /// Gives everything that is published from this call on, to be read at the pace of the caller.
    /// </summary>
    /// <param name="cancellation">Cancels the reading.</param>
    /// <returns>The values, which end with the broadcast. They are kept until they are read, and can be read once.</returns>
    IAsyncEnumerable<T> Events(CancellationToken cancellation = default);

    /// <summary>
    /// Sends a value to everyone who is watching now. Does nothing after the end.
    /// </summary>
    /// <param name="value">The value.</param>
    void Publish(T value);

    /// <summary>
    /// Waits until everything published so far has been handed to every watcher there is now. It does not wait when a watcher is what asks, as that one would wait for itself.
    /// </summary>
    /// <param name="cancellation">Ends the wait early, without an exception.</param>
    /// <returns>A task that completes when the watchers have been called with it.</returns>
    Task Delivered(CancellationToken cancellation = default);

    /// <summary>
    /// Ends the broadcast. What was published is still delivered.
    /// </summary>
    void Complete();
}

/// <inheritdoc />
/// <param name="failed">Told what a watcher threw, or <see langword="null" /> to pass over it.</param>
internal sealed class Broadcast<T>(Action<Exception>? failed = null) : IBroadcast<T>
{
    private readonly object gate = new();

    private readonly List<Watcher> watchers = [];

    private readonly List<Channel<T>> readers = [];

    private bool ended;

    /// <inheritdoc />
    public IDisposable Watch(Action<T> watcher)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        Watcher added = new(watcher, Drop, failed);

        lock (gate)
        {
            if (ended)
            {
                added.End();
            }
            else
            {
                watchers.Add(added);
            }
        }

        return added;
    }

    /// <inheritdoc />
    public IAsyncEnumerable<T> Events(CancellationToken cancellation = default)
    {
        Channel<T> reader = Channel.CreateUnbounded<T>();

        lock (gate)
        {
            if (ended)
            {
                reader.Writer.TryComplete();
            }
            else
            {
                readers.Add(reader);
            }
        }

        return Read(reader, cancellation);
    }

    /// <inheritdoc />
    public void Publish(T value)
    {
        lock (gate)
        {
            if (ended)
            {
                return;
            }

            foreach (Watcher watcher in watchers)
            {
                watcher.Post(value);
            }

            foreach (Channel<T> reader in readers)
            {
                reader.Writer.TryWrite(value);
            }
        }
    }

    /// <inheritdoc />
    public async Task Delivered(CancellationToken cancellation = default)
    {
        if (WatcherCall.IsCurrent)
        {
            return;
        }

        Task delivered;

        lock (gate)
        {
            delivered = Task.WhenAll(watchers.Select(watcher => watcher.Mark()));
        }

        try
        {
            await delivered.WaitAsync(cancellation);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <inheritdoc />
    public void Complete()
    {
        lock (gate)
        {
            ended = true;

            // The watchers stay, as what they were not called with yet can still be waited for.
            foreach (Watcher watcher in watchers)
            {
                watcher.End();
            }

            foreach (Channel<T> reader in readers)
            {
                reader.Writer.TryComplete();
            }

            readers.Clear();
        }
    }

    private async IAsyncEnumerable<T> Read(Channel<T> reader, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        try
        {
            await foreach (T value in reader.Reader.ReadAllAsync(cancellation))
            {
                yield return value;
            }
        }
        finally
        {
            lock (gate)
            {
                readers.Remove(reader);
            }

            reader.Writer.TryComplete();
        }
    }

    private void Drop(Watcher watcher)
    {
        lock (gate)
        {
            watchers.Remove(watcher);
        }
    }

    // A value, or a mark that is set when everything before it was handed over.
    private readonly record struct Delivery(T? Value, TaskCompletionSource? Marker);

    private sealed class Watcher : IDisposable
    {
        public Watcher(Action<T> watcher, Action<Watcher> dropped, Action<Exception>? failed)
        {
            this.watcher = watcher;
            this.dropped = dropped;
            this.failed = failed;
            running = Task.Run(Run);
        }

        private readonly Action<T> watcher;

        private readonly Action<Watcher> dropped;

        private readonly Action<Exception>? failed;

        private readonly Channel<Delivery> queue = Channel.CreateUnbounded<Delivery>(new UnboundedChannelOptions { SingleReader = true });

        private readonly Task running;

        private volatile bool stopped;

        public void Post(T value)
            => queue.Writer.TryWrite(new Delivery(value, null));

        public void End()
            => queue.Writer.TryComplete();

        public Task Mark()
        {
            TaskCompletionSource marker = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return queue.Writer.TryWrite(new Delivery(default, marker)) ? marker.Task : running;
        }

        public void Dispose()
        {
            stopped = true;
            End();
            dropped(this);
        }

        private async Task Run()
        {
            await foreach (Delivery delivery in queue.Reader.ReadAllAsync())
            {
                if (delivery.Marker is { } marker)
                {
                    marker.TrySetResult();
                }
                else if (!stopped)
                {
                    Call(delivery.Value!);
                }
            }
        }

        private void Call(T value)
        {
            try
            {
                WatcherCall.Run(() => watcher(value));
            }
            catch (Exception exception)
            {
                Report(exception);
            }
        }

        // A logger that throws must not end the deliveries either.
        private void Report(Exception exception)
        {
            try
            {
                failed?.Invoke(exception);
            }
            catch (Exception)
            {
            }
        }
    }
}
