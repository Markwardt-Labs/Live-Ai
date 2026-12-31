namespace Markwardt.LiveAi;

/// <summary>
/// A question the AI puts to the user (see <see cref="PromptAsker" />).
/// </summary>
public sealed record PromptQuestion
{
    /// <summary>
    /// Gets what the AI asks.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets a short title for the question, or <see langword="null" /> for none.
    /// </summary>
    public string? Header { get; init; }

    /// <summary>
    /// Gets the answers to choose from, which have different labels; none when the question is answered in the user's own words.
    /// </summary>
    public IReadOnlyList<PromptQuestionOption> Options { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the user may choose any number of the <see cref="Options" />, none included, instead of exactly one.
    /// </summary>
    public bool AllowsMultiple { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user may answer in their own words. It is always so for a question without <see cref="Options" />.
    /// </summary>
    public bool AllowsOther { get; init; }
}
