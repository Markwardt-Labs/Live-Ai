namespace Markwardt.LiveAi;

/// <summary>
/// An image model a service offers, as <see cref="IPrompter.ListModels(PromptImageSetup, CancellationToken)" /> lists it.
/// </summary>
public sealed record PromptImageModel
{
    /// <summary>
    /// Gets the name the service takes for the model, which goes into <see cref="PromptImageModels" /> (for Stable Diffusion the title of the checkpoint).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets the name to show for the model, or <see langword="null" /> to use <see cref="Id" />.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets what a generator can do with this model beyond a prompt, a size and a quality. It goes by the name of the model, as the services do not say.
    /// </summary>
    public required PromptImageFeatures Features { get; init; }

    /// <summary>
    /// Gets when the service published the model, or <see langword="null" /> when it does not say.
    /// </summary>
    public DateTimeOffset? Created { get; init; }

    /// <summary>
    /// Gets the capabilities for which this model is used when a setup names none, as of this list. Only OpenAI chooses by itself.
    /// </summary>
    public IReadOnlyList<PromptImageCapability> Automatic { get; init; } = [];
}
