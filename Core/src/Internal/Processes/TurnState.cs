namespace Markwardt.LiveAi;

/// <summary>
/// How far the work on a prompt or a compaction is, as an <see cref="ITurnTracker" /> follows it.
/// </summary>
internal enum TurnState
{
    /// <summary>
    /// Nothing was sent to the tool yet, such as while the conversation is being opened.
    /// </summary>
    Idle,

    /// <summary>
    /// The work is being sent, and the tool has not taken it yet.
    /// </summary>
    Sending,

    /// <summary>
    /// The tool is working.
    /// </summary>
    Running,

    /// <summary>
    /// The tool is working and was asked to stop.
    /// </summary>
    Interrupted,

    /// <summary>
    /// The work has ended.
    /// </summary>
    Done
}
