namespace Markwardt.LiveAi;

/// <summary>
/// The tool could not reach the model and is about to try again, so nothing happens for a while.
/// </summary>
public sealed record PromptRetryEvent : PromptEvent
{
    /// <summary>
    /// Gets which retry this is, from 1. For a tool that does not number them, the library counts.
    /// </summary>
    public required int Attempt { get; init; }

    /// <summary>
    /// Gets the most retries the tool makes, or <see langword="null" /> when it does not say.
    /// </summary>
    public int? MostAttempts { get; init; }

    /// <summary>
    /// Gets how long the tool waits before the retry, or <see langword="null" /> when it does not say.
    /// </summary>
    public TimeSpan? Delay { get; init; }

    /// <summary>
    /// Gets what the attempt before it failed with.
    /// </summary>
    public required PromptFailure Failure { get; init; }
}
