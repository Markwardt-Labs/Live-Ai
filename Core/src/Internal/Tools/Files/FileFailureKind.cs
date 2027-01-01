namespace Markwardt.LiveAi;

/// <summary>
/// The kinds of failure of work on files that a caller tells apart.
/// </summary>
internal enum FileFailureKind
{
    /// <summary>
    /// Any other failure.
    /// </summary>
    Other,

    /// <summary>
    /// A file does not exist.
    /// </summary>
    FileNotFound,

    /// <summary>
    /// A folder does not exist.
    /// </summary>
    FolderNotFound,

    /// <summary>
    /// A path may not be reached or changed.
    /// </summary>
    Refused,

    /// <summary>
    /// A pattern or a path makes no sense.
    /// </summary>
    Argument,

    /// <summary>
    /// A regular expression took too long.
    /// </summary>
    Timeout
}
