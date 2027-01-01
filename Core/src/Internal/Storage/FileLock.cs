namespace Markwardt.LiveAi;

/// <summary>
/// A file that is held, which no other holder in this process or another can hold at the same time. It is let go when it is disposed, or by the system when the process ends.
/// </summary>
internal interface IFileLock : IDisposable
{
    /// <summary>
    /// Deletes the file while it is still held, so that nobody can take it between the two. Whoever opened it meanwhile notices that it is gone.
    /// </summary>
    void Remove();
}

/// <inheritdoc />
internal sealed class FileLock : IFileLock
{
    /// <summary>
    /// Takes a file, which is made when it is not there.
    /// </summary>
    /// <param name="path">The full path of the file, whose folder exists.</param>
    /// <returns>The held file, or <see langword="null" /> when another holds it.</returns>
    /// <exception cref="IOException">The file cannot be opened for another reason.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be opened.</exception>
    public static IFileLock? TryTake(string path)
    {
        // On Windows a held file can only be deleted when it is shared for that, which still keeps others from opening it.
        FileStreamOptions options = new() { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = OperatingSystem.IsWindows() ? FileShare.Delete : FileShare.None };

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        while (true)
        {
            FileStream stream;

            try
            {
                stream = new FileStream(path, options);
            }
            catch (IOException exception) when (IsHeld(exception))
            {
                return null;
            }

            try
            {
                if (IsAt(stream, path))
                {
                    return new FileLock(stream, path);
                }
            }
            catch
            {
                stream.Dispose();
                throw;
            }

            stream.Dispose();
        }
    }

    // EWOULDBLOCK on Linux and on macOS, and ERROR_SHARING_VIOLATION.
    private static bool IsHeld(IOException exception)
        => exception.HResult is 11 or 35 or unchecked((int)0x80070020);

    // Outside Windows the previous holder can have deleted the file between its opening and its locking here, and then the lock is on a file nobody else will open. A time only this holder can have set tells the two apart.
    private static bool IsAt(FileStream stream, string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        DateTime mark = DateTime.UnixEpoch.AddSeconds(Random.Shared.Next(1, int.MaxValue));
        File.SetLastWriteTimeUtc(stream.SafeFileHandle, mark);
        return File.GetLastWriteTimeUtc(path) == mark;
    }

    private FileLock(FileStream stream, string path)
    {
        this.stream = stream;
        this.path = path;
    }

    private readonly FileStream stream;

    private readonly string path;

    /// <inheritdoc />
    public void Remove()
        => File.Delete(path);

    /// <inheritdoc />
    public void Dispose()
        => stream.Dispose();
}
