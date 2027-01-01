namespace Markwardt.LiveAi;

/// <summary>
/// The kinds of <see cref="PromptEngineEvent" />.
/// </summary>
internal enum PromptEngineEventKind
{
    /// <summary>
    /// The engine named the session that the work runs in.
    /// </summary>
    Session,

    /// <summary>
    /// The AI wrote text for the user.
    /// </summary>
    Reply,

    /// <summary>
    /// Something happened that is not text: a tool call, its result, what the prompt used, or the subscription status.
    /// </summary>
    Event,

    /// <summary>
    /// The AI finished the prompt.
    /// </summary>
    Finished,

    /// <summary>
    /// The AI reported a failure.
    /// </summary>
    Failed,

    /// <summary>
    /// The tool recorded input that carried an identifier (<see cref="PromptInput.Id" />), so the AI has it.
    /// </summary>
    Read,

    /// <summary>
    /// The tool said whether the subscription's limit is reached: <see cref="PromptEngineEvent.Failure" /> is set when it is. It is not reported further.
    /// </summary>
    Limited,

    /// <summary>
    /// The tool said that a compaction failed while it reports the work as done. It is not reported further.
    /// </summary>
    Uncompacted,

    /// <summary>
    /// The model answers, told by a tool that leaves out what it writes. It is not reported further.
    /// </summary>
    Working
}
