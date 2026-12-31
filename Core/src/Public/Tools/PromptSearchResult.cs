namespace Markwardt.LiveAi;

/// <summary>
/// One result of an <see cref="IPromptSearch" />.
/// </summary>
public sealed record PromptSearchResult
{
    /// <summary>
    /// Gets the title of the page.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets the address of the page.
    /// </summary>
    public required string Address { get; init; }

    /// <summary>
    /// Gets a short piece of the page, empty for none.
    /// </summary>
    public string Snippet { get; init; } = string.Empty;
}
