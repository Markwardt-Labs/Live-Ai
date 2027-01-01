namespace Markwardt.LiveAi;

/// <summary>
/// What a session runs on: the provider, the model that was chosen for the <see cref="IPromptSessionConfiguration.Model" /> asked for, and the settings of the model. Two are equal when all of it is.
/// </summary>
public sealed record PromptRunning
{
    /// <summary>
    /// Gets the provider.
    /// </summary>
    public required PromptProvider Provider { get; init; }

    /// <summary>
    /// Gets the identifier of the model, as the tool takes it.
    /// </summary>
    public required string ModelId { get; init; }

    /// <summary>
    /// Gets the name of the model for display, which is its identifier when the tool gives it none.
    /// </summary>
    public required string ModelName { get; init; }

    /// <summary>
    /// Gets the effort level, as the tool names it (such as <c>high</c>), or <see langword="null" /> for a model without one.
    /// </summary>
    public string? Effort { get; init; }

    /// <summary>
    /// Gets the other settings of the model, by the identifiers and with the values the tool uses. Which there are depends on the tool and the model.
    /// </summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    /// <inheritdoc />
    public bool Equals(PromptRunning? other)
        => other is not null && Provider == other.Provider && ModelId == other.ModelId && ModelName == other.ModelName && Effort == other.Effort
            && Settings.Count == other.Settings.Count && Settings.All(setting => other.Settings.TryGetValue(setting.Key, out string? value) && value == setting.Value);

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(Provider, ModelId, ModelName, Effort, Settings.Count);
}
