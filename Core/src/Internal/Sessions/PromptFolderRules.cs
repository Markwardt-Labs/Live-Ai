namespace Markwardt.LiveAi;

/// <summary>
/// Says which folders an application can choose for a session. The library removes what is in the temporary folder, so a folder that could hold something else of worth is refused.
/// </summary>
internal interface IPromptFolderRules
{
    /// <summary>
    /// Checks the folders that were chosen.
    /// </summary>
    /// <param name="temp">The temporary folder, or <see langword="null" /> for the library's own.</param>
    /// <param name="sessionStorage">The folder of the session storage, or <see langword="null" /> for the library's own.</param>
    /// <param name="apart">Folders, such as the workspace, that the chosen ones may neither be, be in nor hold.</param>
    /// <returns>The folders as full paths, or <see langword="null" /> when none was chosen.</returns>
    /// <exception cref="PromptException">One cannot be used (<see cref="PromptFailureKind.Configuration" />).</exception>
    PromptSessionFolders? Check(string? temp, string? sessionStorage, IReadOnlyList<string> apart);

    /// <summary>
    /// Refuses a workspace that the chosen folders of a session do not stay apart from.
    /// </summary>
    /// <param name="folders">The folders.</param>
    /// <param name="workspace">The workspace the session is to have.</param>
    /// <exception cref="PromptException">It is one of them, in one or around one (<see cref="PromptFailureKind.Configuration" />).</exception>
    void CheckWorkspace(PromptSessionFolders folders, string workspace);
}

/// <inheritdoc />
/// <param name="dataFolder">The data folder of the library, or <see langword="null" /> when there is none.</param>
/// <param name="locks">Tells which temporary folders sessions hold, or <see langword="null" /> for the default.</param>
internal sealed class PromptFolderRules(string? dataFolder, IChosenFolderLocks? locks = null) : IPromptFolderRules
{
    private readonly IChosenFolderLocks locks = locks ?? new ChosenFolderLocks();

    /// <inheritdoc />
    public PromptSessionFolders? Check(string? temp, string? sessionStorage, IReadOnlyList<string> apart)
    {
        if (temp is null && sessionStorage is null)
        {
            return null;
        }

        PromptSessionFolders folders = new(temp is null ? null : Unused(Checked(temp, apart)), sessionStorage is null ? null : Checked(sessionStorage, apart));

        if (folders is { Temp: { } first, SessionStorage: { } second } && Overlap(Real(first), Real(second)))
        {
            throw Refused(second, $"it has to be apart from the temporary folder '{first}'");
        }

        return folders;
    }

    /// <inheritdoc />
    public void CheckWorkspace(PromptSessionFolders folders, string workspace)
    {
        string real = Real(workspace);

        foreach (string folder in new[] { folders.Temp, folders.SessionStorage }.OfType<string>())
        {
            if (Overlap(Real(folder), real))
            {
                throw Refused(folder, $"it has to be apart from the workspace '{workspace}'");
            }
        }
    }

    private string Checked(string path, IReadOnlyList<string> apart)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw Refused(path, "it has to be a full path");
        }

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

        if (!Directory.Exists(full) || new DirectoryInfo(full).LinkTarget is not null)
        {
            throw Refused(path, "it has to be a folder that exists, and not a link to one");
        }

        string real = Real(full);

        if (real == Path.GetPathRoot(real) || IsWithin(Real(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), real) || IsWithin(Real(Path.GetTempPath()), real))
        {
            throw Refused(path, "it cannot be the top of the file system, the home folder, the temporary folder of the system or a folder around one of those");
        }

        if (dataFolder is not null && Overlap(real, Real(dataFolder)))
        {
            throw Refused(path, "it has to be apart from the data folder of the library");
        }

        return apart.FirstOrDefault(other => Overlap(real, Real(other))) is { } near ? throw Refused(path, $"it has to be apart from '{near}'") : full;
    }

    // What is in the temporary folder is removed, so it may hold nothing but what a session that did not close left there.
    private string Unused(string folder)
    {
        using (IDisposable free = locks.Take(folder) ?? throw Refused(folder, "another session uses it as its temporary folder"))
        {
        }

        try
        {
            bool isUnused = new FileInfo(Path.Combine(folder, SessionTemp.MarkerName)) is { Exists: true, LinkTarget: null } || Directory.EnumerateFileSystemEntries(folder).All(entry => SessionTemp.IsKept(Path.GetFileName(entry)));
            return isUnused ? folder : throw Refused(folder, "as the temporary folder it has to be empty, or one that a session which did not close left files in");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Refused(folder, $"it cannot be looked at ({exception.Message})");
        }
    }

    // Where the path leads, so that a link on the way does not hide that two folders are one.
    private string Real(string path)
    {
        if (path.Length == 0)
        {
            return path;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(new DiskStore(Path.GetFullPath(path), false).Resolve("."));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Refused(path, $"it cannot be looked at ({exception.Message})");
        }
    }

    private bool Overlap(string first, string second)
        => IsWithin(first, second) || IsWithin(second, first);

    private bool IsWithin(string inner, string outer)
    {
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return inner.Length > 0 && outer.Length > 0 && (inner.Equals(outer, comparison) || inner.StartsWith(Path.EndsInDirectorySeparator(outer) ? outer : outer + Path.DirectorySeparatorChar, comparison));
    }

    private PromptException Refused(string path, string reason)
        => new(PromptFailureKind.Configuration, $"The folder '{path}' cannot be used for the session: {reason}.", "bad_folder");
}
