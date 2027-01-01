namespace Markwardt.LiveAi;

/// <summary>
/// Compares two paths by which of them <see cref="IFolderWalker" /> comes to first: the files of a folder before those of the folders in it, by name.
/// </summary>
internal sealed class WalkOrder : IComparer<string>
{
    /// <inheritdoc />
    public int Compare(string? x, string? y)
    {
        string[] first = (x ?? string.Empty).Split('/');
        string[] second = (y ?? string.Empty).Split('/');

        for (int index = 0; index < first.Length && index < second.Length; index++)
        {
            bool isFirstFile = index == first.Length - 1;

            if (isFirstFile != (index == second.Length - 1))
            {
                return isFirstFile ? -1 : 1;
            }

            if (string.CompareOrdinal(first[index], second[index]) is not 0 and int order)
            {
                return order;
            }
        }

        return 0;
    }
}
