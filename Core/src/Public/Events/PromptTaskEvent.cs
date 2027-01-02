namespace Markwardt.LiveAi;

/// <summary>
/// A background task of the session ended: a shell command or a helper the AI started to work while it goes on. It is reported whether or not the AI hears of it, also for a task that was stopped, and can come while the session is waiting.
/// </summary>
public sealed record PromptTaskEvent : PromptEvent
{
    /// <summary>
    /// Gets the identifier the AI knows the task by, such as <c>task-1</c>. It is unique within the session.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets the identifier of the tool call that started the task (<see cref="PromptToolCallEvent.Id" />), or <see langword="null" /> when it is not known.
    /// </summary>
    public string? CallId { get; init; }

    /// <summary>
    /// Gets what the task ran: the command line, or what the helper was asked.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// Gets a value indicating whether the task was a helper and not a shell command.
    /// </summary>
    public bool IsHelper { get; init; }

    /// <summary>
    /// Gets how the task ended.
    /// </summary>
    public required PromptTaskOutcome Outcome { get; init; }

    /// <summary>
    /// Gets the exit code of a command that ran to its end, or <see langword="null" />.
    /// </summary>
    public int? ExitCode { get; init; }
}
