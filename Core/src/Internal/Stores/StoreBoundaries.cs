namespace Markwardt.LiveAi;

/// <summary>
/// A store in which some folders are places of their own, where what holds for the folders around them does not.
/// </summary>
internal interface IStoreBoundaries
{
    /// <summary>
    /// Tells whether a folder is such a place.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Whether it is the top of one.</returns>
    bool IsBoundary(string folder);
}
