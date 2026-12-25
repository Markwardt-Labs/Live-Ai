namespace Markwardt.LiveAi;

/// <summary>
/// What a session asks of the model its next prompt runs on.
/// </summary>
internal sealed record PromptModelRequest
{
    /// <summary>
    /// Gets which model is asked for.
    /// </summary>
    public PromptModelTarget Model { get; init; } = PromptCapability.Balanced;

    /// <summary>
    /// Gets how much effort is asked for.
    /// </summary>
    public PromptEffortTarget Effort { get; init; } = PromptEffort.High;
}
