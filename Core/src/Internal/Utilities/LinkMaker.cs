namespace Markwardt.LiveAi;

/// <summary>
/// Makes one file or folder reachable at another place, also where the system refuses symbolic links, as Windows does without its developer mode.
/// </summary>
internal interface ILinkMaker
{
    /// <summary>
    /// Gets whether a file can be a copy rather than a link, which then does not follow changes on either side.
    /// </summary>
    bool Copies { get; }

    /// <summary>
    /// Makes a link to a folder: a symbolic link, or else a junction.
    /// </summary>
    /// <param name="link">The full path of the link, where nothing is yet.</param>
    /// <param name="target">The full path of the folder.</param>
    /// <exception cref="IOException">No link can be made.</exception>
    void LinkFolder(string link, string target);

    /// <summary>
    /// Makes a link to a file: a symbolic link, or else a hard link, or else a copy.
    /// </summary>
    /// <param name="link">The full path of the link, where nothing is yet.</param>
    /// <param name="target">The full path of the file.</param>
    /// <exception cref="IOException">Not even a copy can be made.</exception>
    void LinkFile(string link, string target);
}

/// <inheritdoc />
/// <param name="symbolic">Whether to try symbolic links.</param>
internal sealed class LinkMaker(bool symbolic = true) : ILinkMaker
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateHardLinkW")]
    private static extern bool CreateHardLink(string link, string target, nint security);

    /// <inheritdoc />
    public bool Copies => !symbolic || OperatingSystem.IsWindows();

    /// <inheritdoc />
    public void LinkFolder(string link, string target)
    {
        if (TrySymbolic(() => Directory.CreateSymbolicLink(link, target)))
        {
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new IOException($"'{link}' could not be linked to '{target}'.");
        }

        // The only way to a junction that needs no device calls.
        ProcessStartInfo start = new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"mklink /J \"{link}\" \"{target}\"\"") { CreateNoWindow = true, UseShellExecute = false };
        using Process process = Process.Start(start) ?? throw new IOException($"'{link}' could not be linked to '{target}'.");
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new IOException($"'{link}' could not be linked to '{target}'.");
        }
    }

    /// <inheritdoc />
    public void LinkFile(string link, string target)
    {
        if (!TrySymbolic(() => File.CreateSymbolicLink(link, target)) && !(OperatingSystem.IsWindows() && CreateHardLink(link, target, 0)))
        {
            File.Copy(target, link);
        }
    }

    private bool TrySymbolic(Action make)
    {
        try
        {
            if (symbolic)
            {
                make();
            }

            return symbolic;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
