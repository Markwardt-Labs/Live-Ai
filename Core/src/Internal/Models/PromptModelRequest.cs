namespace Markwardt.LiveAi;

/// <summary>
/// What a session asks of the model its next prompt runs on.
/// </summary>
internal sealed record PromptModelRequest
{
    /// <summary>
    /// Gets how capable the model is, which decides when no model is named or the named one is gone.
    /// </summary>
    public PromptCapability Capability { get; init; } = PromptCapability.Balanced;

    /// <summary>
    /// Gets how much effort the model puts in, which decides when no level is named.
    /// </summary>
    public PromptEffort Effort { get; init; } = PromptEffort.High;

    /// <summary>
    /// Gets the model asked for by name, or <see langword="null" />.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// Gets the version asked for, or <see langword="null" /> for the latest.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>
    /// Gets the effort level asked for by name, or <see langword="null" />.
    /// </summary>
    public string? EffortLevel { get; init; }
}
