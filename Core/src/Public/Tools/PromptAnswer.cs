namespace Markwardt.LiveAi;

/// <summary>
/// The user's reply to a <see cref="PromptQuestion" />. The library checks it against the question, and an answer that does not fit reaches the AI as an error.
/// </summary>
public sealed record PromptAnswer
{
    /// <summary>
    /// Makes an answer that chooses options.
    /// </summary>
    /// <param name="labels">The labels of the chosen options.</param>
    /// <returns>The answer.</returns>
    public static PromptAnswer Choose(params IReadOnlyList<string> labels)
        => new() { Choices = labels };

    /// <summary>
    /// Makes an answer in the user's own words.
    /// </summary>
    /// <param name="text">The words.</param>
    /// <returns>The answer.</returns>
    public static PromptAnswer Write(string text)
        => new() { Other = text };

    /// <summary>
    /// Gets the labels of the chosen <see cref="PromptQuestion.Options" />, as they are written there.
    /// </summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>
    /// Gets what the user wrote, or <see langword="null" /> for nothing. It is only allowed with <see cref="PromptQuestion.AllowsOther" /> or without options.
    /// </summary>
    public string? Other { get; init; }
}
