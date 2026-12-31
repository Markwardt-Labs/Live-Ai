namespace Markwardt.LiveAi;

/// <summary>
/// A background task that is stored with its session, so that the AI can be told what became of it.
/// </summary>
internal sealed record PromptStoredTask
{
    /// <summary>
    /// Gets the identifier the AI knows the task by.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets what the task ran, shortened to one line.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// Gets what is known of the task.
    /// </summary>
    public PromptStoredTaskState State { get; init; }
}
