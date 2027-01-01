namespace Markwardt.LiveAi;

/// <summary>
/// Input that waits for the AI or was given to it.
/// </summary>
/// <param name="Text">The text.</param>
/// <param name="Attachments">The files that go along.</param>
/// <param name="Request">The identifier of the request the input asks, or <see langword="null" /> for input that asks for no answer.</param>
/// <param name="Notes">The notes that go along.</param>
internal sealed record PromptQueuedInput(string Text, IReadOnlyList<PromptAttachment> Attachments, string? Request, IReadOnlyList<string> Notes)
{
    /// <summary>
    /// Gets the model for the work of this input alone, or <see langword="null" />.
    /// </summary>
    public PromptModelTarget? Model { get; init; }

    /// <summary>
    /// Gets the effort for the work of this input alone, or <see langword="null" />.
    /// </summary>
    public PromptEffortTarget? Effort { get; init; }

    /// <summary>
    /// Gets what completes when the turn of a queued request has come, which runs itself then, or <see langword="null" /> for input.
    /// </summary>
    public TaskCompletionSource? Turn { get; init; }

    /// <summary>
    /// Gets a value indicating whether the input asks for a model or an effort of its own.
    /// </summary>
    public bool HasModel => Model is not null || Effort is not null;

    /// <summary>
    /// Gets a value indicating whether the input can be one piece of work with other input.
    /// </summary>
    public bool CanJoin => !HasModel && Turn is null;
}
