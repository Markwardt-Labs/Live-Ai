namespace Markwardt.LiveAi;

/// <summary>
/// A list of helpers that cannot change and equals another with the same helpers in the same order, so that what is stored can be compared.
/// </summary>
/// <param name="helpers">The helpers, which are copied.</param>
internal sealed class PromptHelperList(IEnumerable<PromptHelper> helpers) : ReadOnlyCollection<PromptHelper>([.. helpers])
{
    /// <inheritdoc />
    public override bool Equals(object? obj)
        => obj is PromptHelperList other && this.SequenceEqual(other);

    /// <inheritdoc />
    public override int GetHashCode()
        => Count;
}
