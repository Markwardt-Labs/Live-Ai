namespace Markwardt.LiveAi;

/// <summary>
/// Keeps a folder that an application chose as a temporary folder to one session at a time, in this program and in others of the same user.
/// </summary>
internal interface IChosenFolderLocks
{
    /// <summary>
    /// Takes a folder.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <returns>What lets it go when disposed, or <see langword="null" /> when another holds it.</returns>
    IDisposable? Take(string folder);
}

/// <inheritdoc />
/// <remarks>The locked file is under the temporary folder of the system, named by where the folder is, since one in the folder could not be read by a copy of it, and the data folder differs between programs. When no file can be locked there, the folder is taken all the same.</remarks>
/// <param name="shared">The folder of this user to lock the files below, or <see langword="null" /> for <see cref="SessionTemp.SharedFolder" />.</param>
internal sealed class ChosenFolderLocks(string? shared = null) : IChosenFolderLocks
{
    private readonly string root = shared ?? SessionTemp.SharedFolder;

    /// <inheritdoc />
    public IDisposable? Take(string folder)
    {
        string parent = Path.Combine(root, "chosen");

        try
        {
            string real = Path.TrimEndingDirectorySeparator(new DiskStore(Path.GetFullPath(folder), false).Resolve("."));
            string key = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? real.ToUpperInvariant() : real;

            if (!SessionTemp.TryOwn(root) || !SessionTemp.TryOwn(parent))
            {
                return new Held(null);
            }

            IFileLock? file = FileLock.TryTake(Path.Combine(parent, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))));
            return file is null ? null : new Held(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Held(null);
        }
    }

    private sealed class Held(IFileLock? file) : IDisposable
    {
        private IFileLock? held = file;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref held, null) is not { } taken)
            {
                return;
            }

            try
            {
                taken.Remove();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // An empty file that stays is taken again by the next one.
            }

            taken.Dispose();
        }
    }
}
