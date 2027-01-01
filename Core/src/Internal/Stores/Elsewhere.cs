namespace Markwardt.LiveAi;

/// <summary>
/// A store whose files may be on another machine, where a program can look through them and copy them without their content coming here.
/// </summary>
internal interface IElsewhere
{
    /// <summary>
    /// Tells which part of what is below a path is elsewhere.
    /// </summary>
    /// <param name="path">The file or folder in this store, which need not exist.</param>
    /// <returns>The part, or <see langword="null" /> when nothing is elsewhere or the path is not within it, so that this store itself is to be used.</returns>
    ElsewherePart? Locate(string path);
}
