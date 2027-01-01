namespace Markwardt.LiveAi;

/// <summary>
/// Removes folders whatever is in them, which a plain delete does not do for content that is read-only.
/// </summary>
internal static class FolderExtensions
{
    extension(DirectoryInfo folder)
    {
        /// <summary>
        /// Deletes the folder with everything in it, also what is marked read-only, such as a module cache of Go or a git repository on Windows. A folder that is not there is left at that, and a link is removed without what it leads to.
        /// </summary>
        /// <exception cref="IOException">Something in the folder could not be deleted. The rest is gone.</exception>
        /// <exception cref="UnauthorizedAccessException">Something in the folder could not be deleted. The rest is gone.</exception>
        public void Remove()
        {
            string path = folder.FullName;

            if (!Directory.Exists(path))
            {
                return;
            }

            try
            {
                Directory.Delete(path, true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            Unlock(new DirectoryInfo(path));

            // Another may have removed it meanwhile.
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }

        /// <summary>
        /// Moves the folder out of the way at once, so that it can be removed later without anyone waiting for it.
        /// </summary>
        /// <param name="into">The folder that takes it, on the same volume, which is made when it is not there.</param>
        /// <returns>The folder at its new place, which is to be removed.</returns>
        /// <exception cref="IOException">The folder could not be moved.</exception>
        /// <exception cref="UnauthorizedAccessException">The folder could not be moved.</exception>
        public DirectoryInfo Detach(string into)
        {
            Directory.CreateDirectory(into);
            string target = Path.Combine(into, Guid.NewGuid().ToString("N"));

            try
            {
                Directory.Move(folder.FullName, target);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A folder that is read-only cannot be given another parent.
                Allow(folder);
                Directory.Move(folder.FullName, target);
            }

            return new DirectoryInfo(target);
        }
    }

    private static void Unlock(DirectoryInfo folder)
    {
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return;
        }

        try
        {
            Allow(folder);

            foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo inner)
                {
                    Unlock(inner);
                }
                else if (OperatingSystem.IsWindows())
                {
                    entry.Attributes &= ~FileAttributes.ReadOnly;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The delete that follows says what is wrong.
        }
    }

    private static void Allow(DirectoryInfo folder)
    {
        if (OperatingSystem.IsWindows())
        {
            folder.Attributes &= ~FileAttributes.ReadOnly;
        }
        else
        {
            folder.UnixFileMode |= UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        }
    }
}
