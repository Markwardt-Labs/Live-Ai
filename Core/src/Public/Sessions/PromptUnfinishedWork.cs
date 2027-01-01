namespace Markwardt.LiveAi;

/// <summary>
/// Work of a session that was cut off because the application ended, or closed the session, before the AI was done (see <see cref="IPromptSession.Unfinished" />).
/// </summary>
public sealed record PromptUnfinishedWork
{
    /// <summary>
    /// Gets the input the work began with, without its attachments, notes and schema.
    /// </summary>
    public required string Input { get; init; }

    /// <summary>
    /// Gets when the work began.
    /// </summary>
    public required DateTimeOffset Started { get; init; }
}
