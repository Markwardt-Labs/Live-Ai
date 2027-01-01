namespace Markwardt.LiveAi;

/// <summary>
/// One thing that happens in a session, as reported on <see cref="IPromptSession" />: a <see cref="PromptMessageEvent" /> (and the <see cref="PromptDeltaEvent" />s that make it up), the <see cref="PromptThinkingEvent" />s of the reasoning that comes before it, a <see cref="PromptNoticeEvent" /> when the tool does something on its own, a <see cref="PromptToolCallEvent" /> and its <see cref="PromptToolResultEvent" />, a <see cref="PromptUsageEvent" />, a <see cref="PromptHelperEvent" /> for what a helper used or failed with, the subscription's <see cref="PromptWindowsEvent" />, a <see cref="PromptRetryEvent" /> while the model cannot be reached, a <see cref="PromptModelChangedEvent" /> when another model answers, a <see cref="PromptWaitingEvent" /> when a prompt waits for a local server, a <see cref="PromptServerEvent" /> when an MCP server of the application was connected or failed, a <see cref="PromptInterruptedEvent" />, a <see cref="PromptTaskEvent" /> when a background task ends, a <see cref="PromptFailureEvent" />, a <see cref="PromptStateEvent" /> when the session changes state or a <see cref="PromptModelEvent" /> when a prompt starts on another model or other settings.
/// </summary>
public abstract record PromptEvent
{
    /// <summary>
    /// Gets the identifier of the piece of work the event belongs to, which all events of one prompt or compaction share. It is <see langword="null" /> for what belongs to the session and not to one piece of work (its state and the ends of background tasks), and for the entries of a history.
    /// </summary>
    public string? Work { get; init; }
}
