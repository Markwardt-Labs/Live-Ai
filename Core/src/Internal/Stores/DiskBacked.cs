namespace Markwardt.LiveAi;

/// <summary>
/// A store whose files are on disk, so that another such store can put a file or folder into it with all the file system keeps of it, such as whether it can be run.
/// </summary>
internal interface IDiskBacked
{
    /// <summary>
    /// Gives the disk folder to write a path of the store into.
    /// </summary>
    /// <param name="path">The path that is going to be written, in this store.</param>
    /// <returns>The disk folder, in which the path is the same, or <see langword="null" /> when this store is not on disk.</returns>
    /// <exception cref="UnauthorizedAccessException">The path cannot be written.</exception>
    DiskStore? Writable(string path);
}
