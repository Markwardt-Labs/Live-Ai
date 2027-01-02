namespace Markwardt.LiveAi;

/// <summary>
/// Passes on what a call or a task puts out while it runs, in pieces that neither come too often nor get too long. It holds what it is given until it is opened.
/// </summary>
internal interface ILiveOutput : IProgress<string>, IDisposable
{
    /// <summary>
    /// Gets the identifier the provider's tool gave the call, or <see langword="null" /> when it is not known.
    /// </summary>
    string? CallId { get; }

    /// <summary>
    /// Passes on what was put out so far and what comes from now on.
    /// </summary>
    void Open();
}

/// <inheritdoc />
/// <param name="clock">The clock the pieces are spaced on.</param>
/// <param name="publish">Takes each piece, one at a time.</param>
internal sealed class LiveOutput(TimeProvider clock, Action<string> publish) : ILiveOutput
{
    private readonly object gate = new();

    private readonly TimeSpan interval = TimeSpan.FromMilliseconds(100);

    private readonly int limit = 8 * 1024;

    private readonly StringBuilder pending = new();

    private long omitted;

    private long? published;

    private ITimer? timer;

    private bool isOpen;

    private bool isEnded;

    /// <summary>
    /// Gets what tells the identifier of the call, or <see langword="null" /> for output that is not of a call.
    /// </summary>
    public Func<string?>? Call { get; init; }

    /// <inheritdoc />
    public string? CallId => Call?.Invoke();

    /// <inheritdoc />
    public void Open()
    {
        lock (gate)
        {
            isOpen = true;
            Publish();
        }
    }

    /// <inheritdoc />
    public void Report(string value)
    {
        lock (gate)
        {
            if (isEnded || string.IsNullOrEmpty(value))
            {
                return;
            }

            pending.Append(value);

            // The start and the end are kept.
            if (pending.Length > limit)
            {
                int excess = pending.Length - limit;
                pending.Remove(limit / 2, excess);
                omitted += excess;
            }

            if (!isOpen || timer is not null)
            {
                return;
            }

            TimeSpan wait = published is { } last ? interval - clock.GetElapsedTime(last) : TimeSpan.Zero;

            if (wait <= TimeSpan.Zero)
            {
                Publish();
            }
            else
            {
                timer = clock.CreateTimer(_ => Due(), null, wait, Timeout.InfiniteTimeSpan);
            }
        }
    }

    /// <summary>
    /// Passes on what is left and drops everything that comes later.
    /// </summary>
    public void Dispose()
    {
        lock (gate)
        {
            isEnded = true;
            Publish();
        }
    }

    private void Due()
    {
        lock (gate)
        {
            Publish();
        }
    }

    // The caller holds the lock, which keeps the pieces in order.
    private void Publish()
    {
        if (!isOpen)
        {
            return;
        }

        timer?.Dispose();
        timer = null;

        // Half of a character waits for its other half.
        string half = !isEnded && pending.Length > 0 && char.IsHighSurrogate(pending[^1]) ? pending[^1].ToString() : string.Empty;
        string text = pending.ToString(0, pending.Length - half.Length);
        pending.Clear().Append(half);

        if (omitted > 0)
        {
            int start = char.IsHighSurrogate(text[(limit / 2) - 1]) ? (limit / 2) - 1 : limit / 2;
            int end = char.IsLowSurrogate(text[limit / 2]) ? (limit / 2) + 1 : limit / 2;
            text = $"{text[..start]}\n[... {omitted} characters left out ...]\n{text[end..]}";
            omitted = 0;
        }

        if (text.Length > 0)
        {
            published = clock.GetTimestamp();
            publish(text);
        }
    }
}
