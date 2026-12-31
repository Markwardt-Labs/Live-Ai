namespace Markwardt.LiveAi;

/// <summary>
/// The tool answers with another model than the one that was chosen, such as after a refusal. The next prompt is given to the chosen model again.
/// </summary>
public sealed record PromptModelChangedEvent : PromptEvent
{
    /// <summary>
    /// Gets the model that was chosen, as the provider names it, or <see langword="null" /> when the tool does not say.
    /// </summary>
    public string? From { get; init; }

    /// <summary>
    /// Gets the model that answers instead.
    /// </summary>
    public required string To { get; init; }

    /// <summary>
    /// Gets why, as the provider names it (Claude: <c>refusal</c> or <c>restriction</c>), or <see langword="null" /> when the tool does not say.
    /// </summary>
    public string? Reason { get; init; }
}
