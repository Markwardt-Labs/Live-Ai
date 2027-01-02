namespace Markwardt.LiveAi;

/// <summary>
/// A helper the AI delegated work to reported what it used, what is left of its subscription's limits or why it failed. It is told on its own, apart from the session's events of those kinds, so that it can be counted against the helper's provider and account: <see cref="IPromptSession.Usage" /> stays the total of the session and its helpers, and <see cref="PromptResult.Usage" /> what the session itself used. Its <see cref="PromptEvent.Work" /> is that of the work that started the helper, also when the helper ends after it.
/// </summary>
public sealed record PromptHelperEvent : PromptEvent
{
    /// <summary>
    /// Gets the identifier of the run of the helper, which all events of one delegated task share.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets the identifier of the <c>delegate</c> call that started the helper (<see cref="PromptToolCallEvent.Id" />), or <see langword="null" /> when it is not known.
    /// </summary>
    public string? CallId { get; init; }

    /// <summary>
    /// Gets the identifier of the background task the helper is (<see cref="PromptTaskEvent.Id" />), or <see langword="null" /> for a helper the AI waits for.
    /// </summary>
    public string? TaskId { get; init; }

    /// <summary>
    /// Gets the name of the helper (<see cref="PromptHelper.Name" />), by which the application knows its setup and account, or <see langword="null" /> for one on the session's own model.
    /// </summary>
    public string? Helper { get; init; }

    /// <summary>
    /// Gets the provider the helper runs on.
    /// </summary>
    public required PromptProvider Provider { get; init; }

    /// <summary>
    /// Gets what the helper reported: a <see cref="PromptUsageEvent" />, a <see cref="PromptWindowsEvent" /> or a <see cref="PromptFailureEvent" />.
    /// </summary>
    public required PromptEvent Happened { get; init; }
}
