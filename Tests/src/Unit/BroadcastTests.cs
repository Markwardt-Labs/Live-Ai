namespace Markwardt.LiveAi.Tests.Unit;

public sealed class BroadcastTests
{
    private readonly Broadcast<int> broadcast = new();

    [Fact]
    public async Task Publish_ReachesEveryWatcherThatIsThereInOrder()
    {
        Recorder<int> first = new();
        Recorder<int> second = new();
        broadcast.Watch(first.Add);
        broadcast.Publish(1);
        broadcast.Watch(second.Add);

        broadcast.Publish(2);
        await broadcast.Delivered();

        Assert.Equal([1, 2], first.Values);
        Assert.Equal([2], second.Values);
    }

    [Fact]
    public async Task ANewWatcher_IsGivenOnlyWhatIsPublishedAfterItCame()
    {
        broadcast.Publish(1);
        broadcast.Publish(2);
        Recorder<int> late = new();

        broadcast.Watch(late.Add);
        broadcast.Publish(3);
        await broadcast.Delivered();

        Assert.Equal([3], late.Values);
    }

    [Fact]
    public async Task ANewWatcherWithNothingPublished_IsGivenNothing()
    {
        Recorder<int> recorder = new();

        broadcast.Watch(recorder.Add);
        await broadcast.Delivered();

        Assert.Empty(recorder.Values);
    }

    [Fact]
    public async Task Dispose_StopsTheWatcherAndIsRepeatable()
    {
        Recorder<int> recorder = new();
        IDisposable subscription = broadcast.Watch(recorder.Add);
        broadcast.Publish(1);
        await broadcast.Delivered();

        subscription.Dispose();
        subscription.Dispose();
        broadcast.Publish(2);
        await broadcast.Delivered();

        Assert.Equal([1], recorder.Values);
    }

    [Fact]
    public async Task Complete_DeliversWhatWasPublishedAndNothingMore()
    {
        Recorder<int> recorder = new();
        broadcast.Watch(recorder.Add);
        broadcast.Publish(1);

        broadcast.Complete();
        broadcast.Complete();
        broadcast.Publish(2);
        Recorder<int> late = new();
        broadcast.Watch(late.Add).Dispose();
        await broadcast.Delivered();
        await recorder.Until(values => values.Count > 0);

        Assert.Equal([1], recorder.Values);
        Assert.Empty(late.Values);
    }

    [Fact]
    public async Task Events_GivesWhatIsPublishedFromTheCallOnUntilTheEnd()
    {
        broadcast.Publish(1);
        IAsyncEnumerable<int> events = broadcast.Events();
        broadcast.Publish(2);
        broadcast.Publish(3);
        broadcast.Complete();

        Assert.Equal([2, 3], await events.ToListAsync());
        Assert.Empty(await broadcast.Events().ToListAsync());
    }

    [Fact]
    public async Task Events_ThatNobodyReads_HoldNothingUpAndCanBeCancelled()
    {
        using CancellationTokenSource cancellation = new();
        IAsyncEnumerable<int> events = broadcast.Events(cancellation.Token);
        broadcast.Publish(1);
        await broadcast.Delivered().WaitAsync(TimeSpan.FromSeconds(5));

        Task<List<int>> reading = events.ToListAsync().AsTask();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Delivered_WaitsForASlowWatcherUntilItIsCancelled()
    {
        using ManualResetEventSlim release = new();
        broadcast.Watch(_ => release.Wait());
        broadcast.Publish(1);
        using CancellationTokenSource cancellation = new();

        Task cancelled = broadcast.Delivered(cancellation.Token);
        Task waiting = broadcast.Delivered();
        await Task.Delay(50);
        Assert.False(cancelled.IsCompleted || waiting.IsCompleted);
        await cancellation.CancelAsync();
        await cancelled.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(waiting.IsCompleted);

        release.Set();
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Delivered_AskedByAWatcherAlsoThroughOtherWork_DoesNotWaitForItself()
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        broadcast.Watch(_ =>
        {
            Task.Run(() => broadcast.Delivered()).Wait(TimeSpan.FromSeconds(10));
            asked.TrySetResult();
        });

        broadcast.Publish(1);

        await asked.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task AWatcherThatThrows_IsReportedAndStillGivenWhatFollows()
    {
        ConcurrentQueue<Exception> failures = new();
        Broadcast<int> broadcast = new(exception =>
        {
            failures.Enqueue(exception);
            throw new InvalidOperationException("bad logger");
        });
        List<int> bad = [];
        Recorder<int> good = new();
        broadcast.Watch(value =>
        {
            bad.Add(value);
            throw new InvalidOperationException("bad watcher");
        });
        broadcast.Watch(good.Add);

        broadcast.Publish(1);
        await broadcast.Delivered();
        broadcast.Publish(2);
        await broadcast.Delivered();

        Assert.Equal([1, 2], bad);
        Assert.Equal(["bad watcher", "bad watcher"], failures.Select(failure => failure.Message));
        Assert.Equal([1, 2], good.Values);
    }

    [Fact]
    public async Task Publish_FromSeveralThreadsWhileWatchersComeAndGo_NeverFails()
    {
        Recorder<int> steady = new();
        broadcast.Watch(steady.Add);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            for (int index = 0; index < 500; index++)
            {
                broadcast.Watch(new Recorder<int>().Add).Dispose();
                broadcast.Publish(worker);
            }
        })));
        await steady.Until(values => values.Count == 2000);

        Assert.Equal(2000, steady.Values.Count);
    }

    [Fact]
    public async Task ASlowWatcher_NeverHoldsUpThePublisherOrTheOtherWatchers()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Recorder<int> quick = new();
        broadcast.Watch(_ => release.Task.Wait());
        broadcast.Watch(quick.Add);

        Task publishing = Task.Run(() =>
        {
            for (int value = 0; value < 100; value++)
            {
                broadcast.Publish(value);
            }
        });
        await publishing.WaitAsync(TimeSpan.FromSeconds(5));
        await quick.Until(values => values.Count == 100);

        Assert.Equal(Enumerable.Range(0, 100), quick.Values);
        release.SetResult();
    }

    [Fact]
    public async Task AWatcherThatPublishesFromItsCallback_DoesNotDeadlockOrReorderWhatTheOthersSee()
    {
        Recorder<int> other = new();
        broadcast.Watch(value =>
        {
            if (value < 100)
            {
                broadcast.Publish(100);
            }
        });
        broadcast.Watch(other.Add);

        broadcast.Publish(1);
        await other.Until(values => values.Count >= 2);

        Assert.Equal([1, 100], other.Values);
    }
}
