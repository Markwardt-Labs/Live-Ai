namespace Markwardt.LiveAi;

/// <summary>
/// What the program that works on files elsewhere is asked to do.
/// </summary>
internal enum FileRequestKind
{
    /// <summary>
    /// Find files by name.
    /// </summary>
    Find,

    /// <summary>
    /// Search the lines of files.
    /// </summary>
    Search,

    /// <summary>
    /// List everything below a folder.
    /// </summary>
    List,

    /// <summary>
    /// Copy a file or a folder.
    /// </summary>
    Copy
}
