namespace Markwardt.LiveAi;

/// <summary>
/// Tells when nothing was done for a time.
/// </summary>
internal interface IIdleClock : IDisposable
{
    /// <summary>
    /// Gets a value indicating whether nothing was done for the time there is now.
    /// </summary>
    bool IsOver { get; }

    /// <summary>
    /// Counts the time from now, since something was just done.
    /// </summary>
    void Touch();

    /// <summary>
    /// Takes the time as it is now, which was changed, and goes on counting.
    /// </summary>
    void Reset();
}

/// <inheritdoc />
/// <param name="time">The clock.</param>
/// <param name="limit">Gives the time, or <see langword="null" /> to never tell.</param>
/// <param name="ended">Is called when the time is over, without a lock held. Something can have been done again by then, which <see cref="IsOver" /> tells.</param>
internal sealed class IdleClock(TimeProvider time, Func<TimeSpan?> limit, Action ended) : IIdleClock
{
    private readonly object gate = new();

    private long since = time.GetTimestamp();

    private ITimer? timer;

    private bool disposed;

    /// <inheritdoc />
    public bool IsOver
    {
        get
        {
            lock (gate)
            {
                return !disposed && Left() <= TimeSpan.Zero;
            }
        }
    }

    /// <inheritdoc />
    public void Touch()
    {
        lock (gate)
        {
            since = time.GetTimestamp();
            Schedule();
        }
    }

    /// <inheritdoc />
    public void Reset()
    {
        lock (gate)
        {
            Schedule();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            timer?.Dispose();
        }
    }

    private TimeSpan? Left()
        => limit() - time.GetElapsedTime(since);

    // The caller holds the lock.
    private void Schedule()
    {
        TimeSpan? left = Left();

        if (disposed || (left is null && timer is null))
        {
            return;
        }

        timer ??= time.CreateTimer(_ => Ring(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        // Timers count whole milliseconds, and one that rings early would only be set again.
        timer.Change(left is { } due ? TimeSpan.FromMilliseconds(Math.Ceiling(Math.Max(0, due.TotalMilliseconds))) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private void Ring()
    {
        lock (gate)
        {
            if (disposed || Left() is not { } left)
            {
                return;
            }

            if (left > TimeSpan.Zero)
            {
                Schedule();
                return;
            }
        }

        ended();
    }
}

/// <summary>
/// Reads the time a caller gives for a session to be idle.
/// </summary>
internal static class IdleClockExtensions
{
    extension(TimeSpan time)
    {
        /// <summary>
        /// Gets the time, or <see langword="null" /> for <see cref="Timeout.InfiniteTimeSpan" />, which turns it off.
        /// </summary>
        public TimeSpan? Limit => time == Timeout.InfiniteTimeSpan ? null : time;
    }
}
