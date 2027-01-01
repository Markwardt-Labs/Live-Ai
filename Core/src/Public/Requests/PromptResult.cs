namespace Markwardt.LiveAi;

/// <summary>
/// What came of a piece of work (see <see cref="IPromptWork.Result" />) or of a question (see <see cref="IPrompter.Ask" />).
/// </summary>
public record PromptResult
{
    /// <summary>
    /// Gets how the work ended.
    /// </summary>
    public required PromptEnd End { get; init; }

    /// <summary>
    /// Gets the answer: everything the AI wrote, one message after another, or with a schema (<see cref="PromptRequestOptions.Schema" />) the last message alone, as JSON text. Work that did not finish has what was written until then. It is empty when there is nothing.
    /// </summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>
    /// Gets the last message the AI wrote, which usually sums up the work, or <see langword="null" /> when it wrote none.
    /// </summary>
    public string? LastMessage { get; init; }

    /// <summary>
    /// Gets what the work used, as far as it came; zero when the tool reported nothing, and for a request that was mixed into other work.
    /// </summary>
    public PromptUsage Usage { get; init; } = new();

    /// <summary>
    /// Gets why the work did not finish, or <see langword="null" /> when it did. Work that was stopped has one of the kind <see cref="PromptFailureKind.Interrupted" />.
    /// </summary>
    public PromptFailure? Failure { get; init; }
}
