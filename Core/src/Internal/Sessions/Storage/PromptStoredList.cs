namespace Markwardt.LiveAi;

/// <summary>
/// A list that cannot change and equals another with the same items in the same order, so that what is stored can be compared.
/// </summary>
/// <param name="items">The items, which are copied.</param>
internal sealed class PromptStoredList<T>(IEnumerable<T> items) : ReadOnlyCollection<T>([.. items])
{
    /// <inheritdoc />
    public override bool Equals(object? obj)
        => obj is PromptStoredList<T> other && this.SequenceEqual(other);

    /// <inheritdoc />
    public override int GetHashCode()
        => Count;
}
