namespace Markwardt.LiveAi;

/// <summary>
/// The model a prompt runs on, with its settings and what there is to say about the choice.
/// </summary>
internal sealed record PromptModelSelection
{
    /// <summary>
    /// Gets the model, whose identifier is what the tool is started with.
    /// </summary>
    public required PromptModel Model { get; init; }

    /// <summary>
    /// Gets the values of the settings of the model.
    /// </summary>
    public required IReadOnlyDictionary<string, string> Settings { get; init; }

    /// <summary>
    /// Gets the name of the model that runs as its latest version, or <see langword="null" /> when the model was not asked for by name, a version was, or the tool did not list its models.
    /// </summary>
    public string? Latest { get; init; }

    /// <summary>
    /// Gets the name to show for <see cref="Latest" />.
    /// </summary>
    public string? LatestName { get; init; }

    /// <summary>
    /// Gets the version number of <see cref="Latest" />.
    /// </summary>
    public string? LatestVersion { get; init; }

    /// <summary>
    /// Gets what is to be said because what was asked for is not what runs.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}
