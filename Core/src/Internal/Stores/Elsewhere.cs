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

/// <summary>
/// Extends <see cref="IElsewhere" /> with copies between two stores that are elsewhere.
/// </summary>
internal static class ElsewhereExtensions
{
    extension(IElsewhere source)
    {
        /// <summary>
        /// Copies a file or folder into another store where both are, if both are elsewhere. The other store refuses what it does not let be written, as it would for a copy that is made here.
        /// </summary>
        /// <param name="from">The file or folder in this store.</param>
        /// <param name="target">The store it is copied to.</param>
        /// <param name="to">Where it goes in <paramref name="target" />.</param>
        /// <param name="cancellation">Cancels the work.</param>
        /// <returns>Whether it was copied, and nothing has changed when it was not.</returns>
        public async Task<bool> TryCopyThere(string from, IStore target, string to, CancellationToken cancellation = default)
        {
            if (source.Locate(from) is not { } part || (target as IElsewhere)?.Locate(to) is not { } other || (target as IDiskBacked)?.Writable(to) is null)
            {
                return false;
            }

            await part.Program.Copy(part.Path, other.Path, cancellation);
            return true;
        }
    }
}
