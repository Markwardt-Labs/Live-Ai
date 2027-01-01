namespace Markwardt.LiveAi;

/// <summary>
/// How a request is run on a session, which decides where the AI answers it (see <see cref="PromptRequestOptions.Mode" />).
/// </summary>
public enum PromptRequestMode
{
    /// <summary>
    /// The request is asked in the main conversation, which is in the <see cref="PromptSessionState.Responding" /> state meanwhile, and its answer is the output of that work. It needs the session to be <see cref="PromptSessionState.Waiting" /> and fails as <see cref="PromptFailureKind.WrongState" /> otherwise.
    /// </summary>
    Direct,

    /// <summary>
    /// The request is mixed into the work the AI does anyway: it is given as input, in the main conversation, and the AI answers it by calling a <c>respond</c> tool with the unique identifier of the request, while its other output continues to flow to <see cref="IPromptSession" />. It can be asked while the session is <see cref="PromptSessionState.Waiting" /> or <see cref="PromptSessionState.Working" />. The answer is a single message with what the AI gave to the tool, and nothing else about the work (its usage, tool calls and messages) is part of the request. Cancelling it only ends the wait: the AI has the input and goes on with it.
    /// </summary>
    Mixed,

    /// <summary>
    /// The request is asked in a copy of the conversation (a fork) in a process of its own, which is thrown away afterwards, so it does not touch the main conversation or its state. It does work with the session storage and the temporary folder of the session, so what it writes there stays. The fork starts from the conversation as the tool has stored it, which does not include what the AI is in the middle of doing. Any session state allows it.
    /// </summary>
    Fork,

    /// <summary>
    /// The request is asked like a <see cref="Direct" /> one, once its turn comes: after the work that runs, and what was queued or is waiting before it. It is work of its own, so nothing is mixed into it. Cancelling it while it waits takes it out. <see cref="IPromptSession.Interrupt" /> stops only the work that runs, and <see cref="IPromptSession.Stop" /> drops what is queued as well. Do not wait for one in a tool of the same session, as the work that waits for the tool would never end.
    /// </summary>
    Queued
}
