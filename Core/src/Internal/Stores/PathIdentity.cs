namespace Markwardt.LiveAi;

/// <summary>
/// A store that can tell which file a path really stands for, so that two stores that reach the same file agree on it.
/// </summary>
internal interface IPathIdentity
{
    /// <summary>
    /// Tells which file or folder a path stands for. It changes nothing and refuses nothing.
    /// </summary>
    /// <param name="path">The path in this store.</param>
    /// <returns>The object that holds the file, or <see langword="null" /> for the disk, and its path there.</returns>
    (object? Holder, string Path) Identify(string path);
}

/// <summary>
/// Tells which file a path stands for in any store.
/// </summary>
internal static class PathIdentityExtensions
{
    extension(IStore store)
    {
        /// <summary>
        /// Tells which file or folder a path of the store stands for, which for a store that cannot tell is the path in that store.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <returns>The object that holds the file, or <see langword="null" /> for the disk, and its path there.</returns>
        public (object? Holder, string Path) IdentifyPath(string path)
            => store is IPathIdentity identity ? identity.Identify(path) : (store, path.Resolved() ?? path);
    }
}
