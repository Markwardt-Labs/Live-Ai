namespace Markwardt.LiveAi;

/// <summary>
/// What the program that works on files elsewhere is sent, as one line of JSON.
/// </summary>
internal sealed record FileRequest
{
    /// <summary>
    /// Gets what is to be done.
    /// </summary>
    public required FileRequestKind Kind { get; init; }

    /// <summary>
    /// Gets the paths the workspace has on the machine that asks, so that a full path the AI wrote is understood as one in the folder the program runs in.
    /// </summary>
    public required IReadOnlyList<string> Folders { get; init; }

    /// <summary>
    /// Gets a value indicating whether only what is inside the workspace may be reached, and its <c>.git</c> not be changed.
    /// </summary>
    public required bool IsSandboxed { get; init; }

    /// <summary>
    /// Gets the folder to look through, or what is copied or deleted.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the first part of the paths that are in the temporary folder of the session, or <see langword="null" /> when none is.
    /// </summary>
    public string? Temp { get; init; }

    /// <summary>
    /// Gets the names of the entries of the temporary folder that are removed, or <see langword="null" /> for none.
    /// </summary>
    public IReadOnlyList<string>? Names { get; init; }

    /// <summary>
    /// Gets where a copy goes.
    /// </summary>
    public string? To { get; init; }

    /// <summary>
    /// Gets the glob pattern to find or the regular expression to search for.
    /// </summary>
    public string? Pattern { get; init; }

    /// <summary>
    /// Gets the glob pattern the files that are searched must match, or <see langword="null" /> for any.
    /// </summary>
    public string? Glob { get; init; }

    /// <summary>
    /// Gets a value indicating whether a search ignores case.
    /// </summary>
    public bool IgnoreCase { get; init; }

    /// <summary>
    /// Gets a value indicating whether a search also looks through what the <c>.gitignore</c> files leave out.
    /// </summary>
    public bool IncludesIgnored { get; init; }

    /// <summary>
    /// Gets the paths that are left out with everything in them, or <see langword="null" /> for none.
    /// </summary>
    public IReadOnlyList<string>? Without { get; init; }
}
