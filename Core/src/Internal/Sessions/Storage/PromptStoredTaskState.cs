namespace Markwardt.LiveAi;

/// <summary>
/// What is known of a stored background task.
/// </summary>
internal enum PromptStoredTaskState
{
    /// <summary>
    /// It runs.
    /// </summary>
    Running,

    /// <summary>
    /// An interrupt of the user stopped it, which the AI is yet to be told.
    /// </summary>
    Stopped,

    /// <summary>
    /// It was running when the session was last closed, or its program ended, and can no longer be followed, which the AI is yet to be told.
    /// </summary>
    Lost
}
