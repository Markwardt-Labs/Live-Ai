namespace Markwardt.LiveAi;

/// <summary>
/// What the program that works on files elsewhere answers, as one line of JSON. It was made where the AI can write, so nothing in it can be relied on.
/// </summary>
internal sealed record FileAnswer
{
    /// <summary>
    /// Gets the files that were found.
    /// </summary>
    public IReadOnlyList<string>? Paths { get; init; }

    /// <summary>
    /// Gets the lines that were found.
    /// </summary>
    public IReadOnlyList<FileMatch>? Matches { get; init; }

    /// <summary>
    /// Gets what is below the folder that was listed.
    /// </summary>
    public IReadOnlyList<StoreEntry>? Entries { get; init; }

    /// <summary>
    /// Gets why it could not be done, or <see langword="null" /> when it was.
    /// </summary>
    public FileFailure? Failure { get; init; }
}
