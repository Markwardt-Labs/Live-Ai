namespace Markwardt.LiveAi;

/// <summary>
/// Remembers whether a tool said that the subscription's limit is reached, which tells a used up allowance from too many requests in a failure that follows.
/// </summary>
internal interface IPromptLimit
{
    /// <summary>
    /// Takes an event of a tool.
    /// </summary>
    /// <param name="output">The event.</param>
    /// <returns>The event, with a failure or a retry for too many requests told as a usage limit when one was reached, or <see langword="null" /> for one that only spoke of the limit.</returns>
    PromptEngineEvent? Apply(PromptEngineEvent output);
}

/// <inheritdoc />
internal sealed class PromptLimit : IPromptLimit
{
    private PromptFailure? reached;

    /// <inheritdoc />
    public PromptEngineEvent? Apply(PromptEngineEvent output)
    {
        if (output.Kind == PromptEngineEventKind.Limited)
        {
            reached = output.Failure;
            return null;
        }

        if (reached is null)
        {
            return output;
        }

        if (output.Kind == PromptEngineEventKind.Failed && output.Cause.Kind == PromptFailureKind.RateLimit)
        {
            return output with { Failure = Limited(output.Cause) };
        }

        return output.Event is PromptRetryEvent { Failure.Kind: PromptFailureKind.RateLimit } retry ? output with { Event = retry with { Failure = Limited(retry.Failure) } } : output;
    }

    private PromptFailure Limited(PromptFailure failure)
        => failure with { Kind = PromptFailureKind.UsageLimit, IsRetryable = false, ResetsAt = reached!.ResetsAt };
}
