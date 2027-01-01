namespace Markwardt.LiveAi;

/// <summary>
/// How <see cref="IPromptSession.Fork" /> branches a conversation.
/// </summary>
public sealed record PromptForkOptions
{
    /// <summary>
    /// Gets the entry of the history to branch at (<see cref="PromptHistoryEntry.Point" />), or <see langword="null" /> for the whole conversation. The branch holds everything up to the end of the exchange the entry belongs to: a prompt and all the AI did to answer it, which is the finest place the providers branch at.
    /// </summary>
    public PromptHistoryPoint? At { get; init; }

    /// <summary>
    /// Gets the existing folder that is the workspace of the branch, or <see langword="null" /> for the workspace of this session. When the library made that one, the branch gets an empty one of its own.
    /// </summary>
    public string? WorkspacePath { get; init; }

    /// <summary>
    /// Gets a value indicating whether to branch at once while a prompt runs, without that prompt, instead of waiting for it to end. During the first prompt the branch has no conversation.
    /// </summary>
    public bool SkipRunning { get; init; }
}
