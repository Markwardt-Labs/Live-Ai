namespace Markwardt.LiveAi;

/// <summary>
/// One thing an engine's command line tool reports while it works on a prompt.
/// </summary>
internal sealed record PromptEngineEvent
{
    /// <summary>
    /// Gets what happened.
    /// </summary>
    public required PromptEngineEventKind Kind { get; init; }

    /// <summary>
    /// Gets the session identifier for <see cref="PromptEngineEventKind.Session" />, the reply text for <see cref="PromptEngineEventKind.Reply" />, the <see cref="PromptInput.Id" /> for <see cref="PromptEngineEventKind.Read" /> or the failure for <see cref="PromptEngineEventKind.Failed" />.
    /// </summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>
    /// Gets what happened for <see cref="PromptEngineEventKind.Event" />.
    /// </summary>
    public PromptEvent? Event { get; init; }

    /// <summary>
    /// Gets what is known about the failure for <see cref="PromptEngineEventKind.Failed" /> and <see cref="PromptEngineEventKind.Uncompacted" />, or the limit that was reached for <see cref="PromptEngineEventKind.Limited" />.
    /// </summary>
    public PromptFailure? Failure { get; init; }

    /// <summary>
    /// Gets the failure a <see cref="PromptEngineEventKind.Failed" /> event reports.
    /// </summary>
    public PromptFailure Cause => Failure ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = Text };
}
