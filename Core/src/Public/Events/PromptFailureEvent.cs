namespace Markwardt.LiveAi;

/// <summary>
/// The work of the session failed. The session itself goes on and returns to waiting, so this is reported on <see cref="IPromptSession" /> and does not end it. A request that was asked directly also throws it, with the same <see cref="Failure" /> object; one asked in a fork only throws.
/// </summary>
public sealed record PromptFailureEvent : PromptEvent
{
    /// <summary>
    /// Gets what went wrong.
    /// </summary>
    public required PromptFailure Failure { get; init; }

    /// <summary>
    /// Gets what went wrong, as text.
    /// </summary>
    public string Message => Failure.Message;

    /// <summary>
    /// Gets the exception behind the failure.
    /// </summary>
    public Exception? Exception { get; init; }
}
