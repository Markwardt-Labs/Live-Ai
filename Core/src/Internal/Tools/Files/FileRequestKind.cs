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
    Copy,

    /// <summary>
    /// Delete a file or a folder, as the AI asked for it.
    /// </summary>
    Delete,

    /// <summary>
    /// Remove entries of the temporary folder of the session that the library is done with, whatever is in them.
    /// </summary>
    Clear
}
