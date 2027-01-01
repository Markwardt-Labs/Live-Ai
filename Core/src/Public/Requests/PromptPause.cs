namespace Markwardt.LiveAi;

/// <summary>
/// Says until when an application should hold its work back after failures. The library itself holds nothing back.
/// </summary>
public interface IPromptPause
{
    /// <summary>
    /// Gets until when to wait, or <see langword="null" /> when work can go on.
    /// </summary>
    DateTimeOffset? Until { get; }

    /// <summary>
    /// Tells of a failure. A usage limit pauses until it resets; what passes with time (too many requests, an overloaded provider, a broken connection) pauses for a wait that doubles with each failure in a row. Any other failure pauses nothing, as waiting does not help.
    /// </summary>
    /// <param name="failure">The failure.</param>
    /// <returns>Whether waiting helps against it.</returns>
    bool Failed(PromptFailure failure);

    /// <summary>
    /// Tells of work that succeeded, which ends the pause.
    /// </summary>
    void Succeeded();

    /// <summary>
    /// Waits until the pause is over, also when it gets longer meanwhile.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes when work can go on, at once when there is no pause.</returns>
    Task Wait(CancellationToken cancellation = default);
}

/// <inheritdoc />
public sealed class PromptPause : IPromptPause
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptPause" /> class.
    /// </summary>
    /// <param name="first">How long the first wait is, or <see langword="null" /> for 10 seconds.</param>
    /// <param name="longest">How long a wait can get, or <see langword="null" /> for 10 minutes. The reset of a usage limit can be later.</param>
    /// <param name="time">The clock, or <see langword="null" /> for the system's.</param>
    /// <exception cref="ArgumentOutOfRangeException">A wait is not positive, or the longest is shorter than the first.</exception>
    public PromptPause(TimeSpan? first = null, TimeSpan? longest = null, TimeProvider? time = null)
    {
        this.first = first ?? TimeSpan.FromSeconds(10);
        this.longest = longest ?? TimeSpan.FromMinutes(10);
        this.time = time ?? TimeProvider.System;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(this.first, TimeSpan.Zero, nameof(first));
        ArgumentOutOfRangeException.ThrowIfLessThan(this.longest, this.first, nameof(longest));
    }

    private readonly object gate = new();

    private readonly TimeProvider time;

    private readonly TimeSpan first;

    private readonly TimeSpan longest;

    private DateTimeOffset? until;

    private int failures;

    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <inheritdoc />
    public DateTimeOffset? Until
    {
        get
        {
            lock (gate)
            {
                return until > time.GetUtcNow() ? until : null;
            }
        }
    }

    /// <inheritdoc />
    public bool Failed(PromptFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        bool helps = failure.Kind == PromptFailureKind.UsageLimit || (failure.IsRetryable ?? failure.Kind is PromptFailureKind.RateLimit or PromptFailureKind.Overloaded or PromptFailureKind.Connection);

        if (!helps)
        {
            return false;
        }

        lock (gate)
        {
            DateTimeOffset now = time.GetUtcNow();
            DateTimeOffset end;

            if (failure.ResetsAt > now)
            {
                end = failure.ResetsAt.Value;
            }
            else if (until > now)
            {
                // Work that was running together fails together, which is one failure and not several in a row.
                return true;
            }
            else
            {
                end = now + TimeSpan.FromTicks((long)Math.Min(longest.Ticks, first.Ticks * Math.Pow(2, failures)));
                failures++;
            }

            if (until is null || end > until)
            {
                Change(end);
            }
        }

        return true;
    }

    /// <inheritdoc />
    public void Succeeded()
    {
        lock (gate)
        {
            failures = 0;

            if (until is not null)
            {
                Change(null);
            }
        }
    }

    /// <inheritdoc />
    public async Task Wait(CancellationToken cancellation = default)
    {
        while (true)
        {
            TimeSpan rest;
            Task change;

            lock (gate)
            {
                rest = (until ?? DateTimeOffset.MinValue) - time.GetUtcNow();
                change = changed.Task;
            }

            if (rest <= TimeSpan.Zero)
            {
                return;
            }

            // A timer takes no more than about 49 days, and a reset can be told wrongly.
            TimeSpan step = rest < TimeSpan.FromDays(1) ? rest : TimeSpan.FromDays(1);

            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            await Task.WhenAny(Task.Delay(step, time, stop.Token), change);
            await stop.CancelAsync();
            cancellation.ThrowIfCancellationRequested();
        }
    }

    private void Change(DateTimeOffset? end)
    {
        until = end;
        changed.TrySetResult();
        changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
