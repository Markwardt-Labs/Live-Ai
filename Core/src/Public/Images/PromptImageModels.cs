namespace Markwardt.LiveAi;

/// <summary>
/// The image model to use for each capability.
/// </summary>
public sealed record PromptImageModels
{
    /// <summary>
    /// Makes the models of a setup that uses one model for both capabilities, which leaves the AI no choice between them.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <returns>The models.</returns>
    public static PromptImageModels All(string model)
        => new() { Fast = model, Strong = model };

    /// <summary>
    /// Gets the model for <see cref="PromptImageCapability.Fast" />, or <see langword="null" /> for the library's choice where it can make one.
    /// </summary>
    public string? Fast { get; init; }

    /// <summary>
    /// Gets the model for <see cref="PromptImageCapability.Strong" />, or <see langword="null" /> for the library's choice where it can make one.
    /// </summary>
    public string? Strong { get; init; }

    /// <summary>
    /// Gets the model named for a capability.
    /// </summary>
    /// <param name="capability">The capability.</param>
    /// <returns>The model, or <see langword="null" /> when none is named for it.</returns>
    public string? For(PromptImageCapability capability)
        => capability == PromptImageCapability.Strong ? Strong : Fast;
}
