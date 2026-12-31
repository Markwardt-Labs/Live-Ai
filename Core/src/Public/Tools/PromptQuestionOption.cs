namespace Markwardt.LiveAi;

/// <summary>
/// One answer a <see cref="PromptQuestion" /> offers.
/// </summary>
public sealed record PromptQuestionOption
{
    /// <summary>
    /// Gets the answer as it is shown, and as it is given back when it is chosen.
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// Gets what choosing it means, or <see langword="null" /> for nothing more than the label.
    /// </summary>
    public string? Description { get; init; }
}
