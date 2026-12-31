namespace Markwardt.LiveAi;

/// <summary>
/// How a background task ended.
/// </summary>
public enum PromptTaskOutcome
{
    /// <summary>
    /// It ran to its end. A command may still have failed, which its exit code says.
    /// </summary>
    Finished,

    /// <summary>
    /// The helper failed, or the command could not be followed.
    /// </summary>
    Failed,

    /// <summary>
    /// The AI, an interrupt or the end of the session stopped it.
    /// </summary>
    Stopped,

    /// <summary>
    /// The command ran longer than it was allowed to and was stopped.
    /// </summary>
    TimedOut
}
