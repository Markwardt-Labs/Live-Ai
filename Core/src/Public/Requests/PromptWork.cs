namespace Markwardt.LiveAi;

/// <summary>
/// A piece of work that was started with <see cref="IPromptSession.Start" />. It can be let go of: the work goes on without it.
/// </summary>
public interface IPromptWork
{
    /// <summary>
    /// Gets the identifier of the work, which its events carry (<see cref="PromptEvent.Work" />). The events of a request in a fork are only given here, and a <see cref="PromptRequestMode.Mixed" /> request has an identifier of its own, which is not that of the work it is mixed into.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Gets the end of the work. The task completes when the session has ended the work, so that a waiting session can be asked again, and never fails: the result says how the work ended.
    /// </summary>
    Task<PromptResult> Result { get; }

    /// <summary>
    /// Gives the events of the work, from its first one whenever this is called, and ends with the work. They are what the session reports with the identifier of the work; its changes of state are not among them.
    /// </summary>
    /// <param name="cancellation">Cancels the reading, not the work.</param>
    /// <returns>The events, which can be read any number of times.</returns>
    IAsyncEnumerable<PromptEvent> Events(CancellationToken cancellation = default);

    /// <summary>
    /// Ends the work, as cancelling the token of <see cref="IPromptSession.Request" /> does: work that waits for its turn is taken out, and work that runs is ended with its process, without a <see cref="PromptInterruptedEvent" />. Of a <see cref="PromptRequestMode.Mixed" /> request it only ends the wait. To stop the AI in an orderly way use <see cref="IPromptSession.Interrupt" />. It does nothing when the work is over.
    /// </summary>
    void Cancel();
}
