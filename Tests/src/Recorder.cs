namespace Markwardt.LiveAi.Tests;

public sealed class Recorder<T>
{
    private readonly object gate = new();

    private readonly List<T> values = [];

    private volatile bool isCompleted;

    public IReadOnlyList<T> Values
    {
        get
        {
            lock (gate)
            {
                return values.ToArray();
            }
        }
    }

    public bool IsCompleted => isCompleted;

    public async Task Until(Func<IReadOnlyList<T>, bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(Values); attempt++)
        {
            await Task.Delay(10);
        }
    }

    public Task Ended()
        => Until(_ => IsCompleted);

    public void Add(T value)
    {
        lock (gate)
        {
            values.Add(value);
        }
    }

    // Completed once the events have ended and the watcher has been called with all of them.
    public async Task Follow(IAsyncEnumerable<T> events)
    {
        int count = await events.CountAsync();
        await Until(values => values.Count >= count);
        isCompleted = true;
    }
}

public static class RecorderExtensions
{
    extension(Recorder<PromptEvent> recorder)
    {
        public IDisposable Watch(IPromptSession session)
        {
            IDisposable watching = session.Watch(recorder.Add);
            _ = recorder.Follow(session.Events());
            return watching;
        }
    }
}
