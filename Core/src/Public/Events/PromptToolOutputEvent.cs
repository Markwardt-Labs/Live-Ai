namespace Markwardt.LiveAi;

/// <summary>
/// A tool or a background task put out text while it runs: what a shell command wrote, or what a tool of the application reported through <see cref="PromptToolCall.Output" />. The pieces of one call or task, put together, are what it wrote, except that one which writes faster than about 8,000 characters in a tenth of a second has the middle of a piece left out, which a line in its place tells.
/// </summary>
public sealed record PromptToolOutputEvent : PromptEvent
{
    /// <summary>
    /// Gets the identifier of the call the text belongs to, from <see cref="PromptToolCallEvent.Id" />, or <see langword="null" /> for a background task. The event comes between the call and its <see cref="PromptToolResultEvent" />.
    /// </summary>
    public string? CallId { get; init; }

    /// <summary>
    /// Gets the identifier of the background task that wrote the text, as its <see cref="PromptTaskEvent" /> has it, or <see langword="null" /> for a call.
    /// </summary>
    public string? TaskId { get; init; }

    /// <summary>
    /// Gets the text, which goes on where the piece before it ended.
    /// </summary>
    public required string Text { get; init; }
}
