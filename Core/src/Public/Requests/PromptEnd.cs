namespace Markwardt.LiveAi;

/// <summary>
/// How a piece of work ended (see <see cref="PromptResult.End" />).
/// </summary>
public enum PromptEnd
{
    /// <summary>
    /// The AI finished and wrote an answer.
    /// </summary>
    Answered,

    /// <summary>
    /// The AI finished without writing anything.
    /// </summary>
    Empty,

    /// <summary>
    /// The work was stopped before the AI was done: interrupted, stopped or cancelled.
    /// </summary>
    Interrupted,

    /// <summary>
    /// The work failed, for the reason <see cref="PromptResult.Failure" /> gives.
    /// </summary>
    Failed
}
