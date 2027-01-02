namespace Markwardt.LiveAi;

/// <summary>
/// The folder of an account, which is marked when a sign-in makes it, so that only such a one is ever deleted.
/// </summary>
internal interface IAccountFolder
{
    /// <summary>
    /// Makes the folder for the current user only, when it is not there, and marks one that is empty.
    /// </summary>
    /// <exception cref="PromptException">The folder cannot be made.</exception>
    void Make();

    /// <summary>
    /// Marks a folder that is there already, so that it can be deleted.
    /// </summary>
    /// <exception cref="PromptException">It is a link, or cannot be written.</exception>
    void Adopt();

    /// <summary>
    /// Refuses a folder that is not to be deleted.
    /// </summary>
    /// <returns>Whether there is a folder.</returns>
    /// <exception cref="PromptException">The folder was not made by a sign-in.</exception>
    bool Check();

    /// <summary>
    /// Deletes the folder with everything in it.
    /// </summary>
    /// <exception cref="PromptException">Something in it could not be deleted.</exception>
    void Delete();
}

/// <inheritdoc />
/// <param name="folder">The folder.</param>
internal sealed class AccountFolder(string folder) : IAccountFolder
{
    // With a separator at its end a link would not be seen as one.
    private readonly string path = Path.TrimEndingDirectorySeparator(folder);

    private readonly string mark = Path.Combine(folder, ".liveai-account");

    /// <inheritdoc />
    public void Make()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            if (!Directory.EnumerateFileSystemEntries(path).Any())
            {
                File.WriteAllText(mark, string.Empty);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PromptException($"The folder of the account could not be made: {exception.Message}", exception);
        }
    }

    /// <inheritdoc />
    public void Adopt()
    {
        if (new DirectoryInfo(path).LinkTarget is not null)
        {
            throw new PromptException("The folder of the account is a link, so it is not taken over.");
        }

        try
        {
            File.WriteAllText(mark, string.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PromptException($"The folder of the account could not be taken over: {exception.Message}", exception);
        }
    }

    /// <inheritdoc />
    public bool Check()
        => Directory.Exists(path) && (File.Exists(mark) && new DirectoryInfo(path).LinkTarget is null ? true : throw new PromptException("The folder of the account was not made by a sign-in of the library, so it is not deleted."));

    /// <inheritdoc />
    public void Delete()
    {
        try
        {
            new DirectoryInfo(path).Remove();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PromptException($"The folder of the account could not be deleted: {exception.Message}", exception);
        }
    }
}
