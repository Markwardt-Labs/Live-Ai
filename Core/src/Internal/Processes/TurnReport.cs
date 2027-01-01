namespace Markwardt.LiveAi;

/// <summary>
/// Adds up what the work on a prompt used and makes the events it ends with, so that the usage is always told before the end.
/// </summary>
internal interface ITurnReport
{
    /// <summary>
    /// Gets what the work used so far.
    /// </summary>
    PromptUsage Total { get; }

    /// <summary>
    /// Begins at nothing, for other work.
    /// </summary>
    void Begin();

    /// <summary>
    /// Adds what a part of the work used, such as a call of the model.
    /// </summary>
    /// <param name="used">What it used.</param>
    void Add(PromptUsage used);

    /// <summary>
    /// Makes the events of work that failed.
    /// </summary>
    /// <param name="failure">What went wrong.</param>
    /// <returns>What was used, unless that is nothing, and the failure.</returns>
    IReadOnlyList<PromptEngineEvent> Failed(PromptFailure failure);

    /// <summary>
    /// Makes the events of work that is done.
    /// </summary>
    /// <returns>What was used, and the end.</returns>
    IReadOnlyList<PromptEngineEvent> Finished();
}

/// <inheritdoc />
internal sealed class TurnReport : ITurnReport
{
    private readonly object gate = new();

    private PromptUsage total = new();

    /// <inheritdoc />
    public PromptUsage Total
    {
        get
        {
            lock (gate)
            {
                return total;
            }
        }
    }

    private PromptEngineEvent Used => PromptEngineEvent.Happened(new PromptUsageEvent { Usage = Total });

    /// <inheritdoc />
    public void Begin()
    {
        lock (gate)
        {
            total = new PromptUsage();
        }
    }

    /// <inheritdoc />
    public void Add(PromptUsage used)
    {
        lock (gate)
        {
            total = total.Plus(used);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<PromptEngineEvent> Failed(PromptFailure failure)
        => Total == new PromptUsage() ? [PromptEngineEvent.Failed(failure)] : [Used, PromptEngineEvent.Failed(failure)];

    /// <inheritdoc />
    public IReadOnlyList<PromptEngineEvent> Finished()
        => [Used, new PromptEngineEvent { Kind = PromptEngineEventKind.Finished }];
}
