namespace Markwardt.LiveAi;

/// <summary>
/// Everything an <see cref="IPromptExecutor" /> needs to run one prompt.
/// </summary>
internal sealed record PromptRun
{
    /// <summary>
    /// Gets the identifier of the work, which its events carry (<see cref="PromptEvent.Work" />).
    /// </summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Gets the prompt text.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets the files that go along with the prompt.
    /// </summary>
    public IReadOnlyList<PromptAttachment> Attachments { get; init; } = [];

    /// <summary>
    /// Gets the notes that go with the prompt.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// Gets the schema the answer must follow, or <see langword="null" /> for an answer in plain text.
    /// </summary>
    public JsonElement? Schema { get; init; }

    /// <summary>
    /// Gets how the request is run on the session.
    /// </summary>
    public PromptRequestMode Mode { get; init; }

    /// <summary>
    /// Gets the model for this prompt alone, or <see langword="null" /> for that of the session.
    /// </summary>
    public PromptModelTarget? Model { get; init; }

    /// <summary>
    /// Gets the effort for this prompt alone, or <see langword="null" /> for that of the session.
    /// </summary>
    public PromptEffortTarget? Effort { get; init; }

    /// <summary>
    /// Gets what is told of the events of the work that <see cref="IPromptExecutor.Execute" /> does not give, as they are not the tool's: that another model runs, that the prompt waits for a server, and its failure.
    /// </summary>
    public Action<PromptEvent>? Aside { get; init; }
}
