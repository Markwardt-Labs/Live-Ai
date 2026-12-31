namespace Markwardt.LiveAi;

/// <summary>
/// Times how long a tool may go on retrying a request to its model before the work is given up.
/// </summary>
internal interface IPromptRetryBudget : IDisposable
{
    /// <summary>
    /// Takes a retry.
    /// </summary>
    /// <param name="failure">What the retry is for.</param>
    void Retried(PromptFailure failure);

    /// <summary>
    /// Takes that the model answers, which ends the retrying.
    /// </summary>
    void Progressed();
}

/// <inheritdoc />
/// <param name="time">The clock.</param>
/// <param name="limit">How long the retrying may last.</param>
/// <param name="fromLatest">Whether the time is counted from the latest retry rather than the first.</param>
/// <param name="expired">Is told what the latest retry was for when the time is up.</param>
internal sealed class PromptRetryBudget(TimeProvider time, TimeSpan limit, bool fromLatest, Action<PromptFailure> expired) : IPromptRetryBudget
{
    private readonly object gate = new();

    private ITimer? timer;

    private PromptFailure? latest;

    private int streak;

    /// <inheritdoc />
    public void Retried(PromptFailure failure)
    {
        lock (gate)
        {
            latest = failure;

            if (timer is not null && !fromLatest)
            {
                return;
            }

            timer?.Dispose();
            int current = ++streak;
            timer = time.CreateTimer(_ => Expire(current), null, limit, Timeout.InfiniteTimeSpan);
        }
    }

    /// <inheritdoc />
    public void Progressed()
    {
        lock (gate)
        {
            streak++;
            timer?.Dispose();
            timer = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
        => Progressed();

    private void Expire(int timed)
    {
        PromptFailure failure;

        lock (gate)
        {
            if (timed != streak)
            {
                return;
            }

            failure = latest!;
        }

        expired(failure with { Message = $"Retried for {limit.TotalMinutes} minutes without success. {failure.Message}" });
    }
}
