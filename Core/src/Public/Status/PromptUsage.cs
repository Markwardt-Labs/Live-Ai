namespace Markwardt.LiveAi;

/// <summary>
/// What a prompt used, as the provider's tool reports it when the prompt is done.
/// </summary>
public sealed record PromptUsage
{
    /// <summary>
    /// Gets the tokens the AI read, not counting those it read from its cache.
    /// </summary>
    public long InputTokens { get; init; }

    /// <summary>
    /// Gets the tokens the AI read from its cache.
    /// </summary>
    public long CachedInputTokens { get; init; }

    /// <summary>
    /// Gets the tokens the AI wrote, including its reasoning.
    /// </summary>
    public long OutputTokens { get; init; }

    /// <summary>
    /// Adds the usage of another prompt to this one.
    /// </summary>
    /// <param name="other">The other usage.</param>
    /// <returns>The sum.</returns>
    internal PromptUsage Plus(PromptUsage other)
        => new()
        {
            InputTokens = InputTokens + other.InputTokens,
            CachedInputTokens = CachedInputTokens + other.CachedInputTokens,
            OutputTokens = OutputTokens + other.OutputTokens
        };
}
