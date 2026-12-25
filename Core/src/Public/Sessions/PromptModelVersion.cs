namespace Markwardt.LiveAi;

/// <summary>
/// One version of a model (<see cref="PromptModelChoice" />).
/// </summary>
public sealed record PromptModelVersion
{
    /// <summary>
    /// Gets the version number, such as <c>5.6</c>, which is what <see cref="IPromptSessionConfiguration.ModelVersion" /> takes, or <see langword="null" /> when it is not known.
    /// </summary>
    public string? Number { get; init; }

    /// <summary>
    /// Gets the name the tool takes for this version.
    /// </summary>
    public required string ModelId { get; init; }

    /// <summary>
    /// Gets the effort levels this version offers, as the tool names them and the weakest first (<see cref="IPromptSessionConfiguration.EffortLevel" />), or none for a model without such a setting.
    /// </summary>
    public IReadOnlyList<string> Efforts { get; init; } = [];

    /// <summary>
    /// Gets the effort level the tool uses when none is asked for, or <see langword="null" /> when it does not say.
    /// </summary>
    public string? DefaultEffort { get; init; }
}
