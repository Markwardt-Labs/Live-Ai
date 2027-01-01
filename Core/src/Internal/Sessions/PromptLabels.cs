namespace Markwardt.LiveAi;

/// <summary>
/// Labels that cannot change and equal others with the same names and values, so that what is stored can be compared.
/// </summary>
/// <param name="labels">The labels, which are copied.</param>
internal sealed class PromptLabels(IEnumerable<KeyValuePair<string, string>> labels) : ReadOnlyDictionary<string, string>(new Dictionary<string, string>(labels, StringComparer.Ordinal))
{
    /// <inheritdoc />
    public override bool Equals(object? obj)
        => obj is PromptLabels other && Count == other.Count && this.All(label => other.TryGetValue(label.Key, out string? value) && value == label.Value);

    /// <inheritdoc />
    public override int GetHashCode()
        => Count;
}
