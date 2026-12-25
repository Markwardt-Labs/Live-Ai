namespace Markwardt.LiveAi;

/// <summary>
/// What a choice of model and effort comes to on a tool right now, as <see cref="IPrompter.Resolve" /> reports it.
/// </summary>
public sealed record PromptModelResolution
{
    /// <summary>
    /// Gets the name the tool is started with.
    /// </summary>
    public required string ModelId { get; init; }

    /// <summary>
    /// Gets the name to show for the model.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the effort level the model runs with, or <see langword="null" /> for a model without such a setting.
    /// </summary>
    public string? EffortLevel { get; init; }

    /// <summary>
    /// Gets what there is to say because what was asked for is not what would run.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}
