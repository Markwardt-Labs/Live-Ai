namespace Markwardt.LiveAi;

/// <summary>
/// What an engine is given when the workspace it works in can be written from a confined place, such as a virtual machine, while the engine itself runs on this computer: nothing in the workspace may then make the engine run a program here.
/// </summary>
internal interface IConfinement
{
    /// <summary>
    /// Keeps the engine from running git, which runs programs that the settings of a repository name.
    /// </summary>
    /// <param name="start">What will be started.</param>
    /// <exception cref="PromptException">The computer cannot be protected this way.</exception>
    void BlockGit(ProcessStartInfo start);

    /// <summary>
    /// Keeps git from taking a folder laid out as a bare repository for one it should work in. The files of such a folder are ordinary files, so an AI that only writes files could make one, with settings that name a program.
    /// </summary>
    /// <param name="start">What will be started.</param>
    void RefuseBareRepositories(ProcessStartInfo start);

    /// <summary>
    /// Keeps the engine from asking the GitHub command line for its account, which Copilot runs on when it has none of its own.
    /// </summary>
    /// <param name="start">What will be started.</param>
    void BlockGitHub(ProcessStartInfo start);
}

/// <summary>
/// The default <see cref="IConfinement" />.
/// </summary>
/// <param name="folder">Where the blocking program is kept, or <see langword="null" /> for a folder of the user's own application data.</param>
internal sealed class Confinement(string? folder = null) : IConfinement
{
    private readonly string bin = Path.Combine(folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Markwardt.LiveAi"), "confined");

    private readonly Lock writing = new();

    /// <inheritdoc />
    public void RefuseBareRepositories(ProcessStartInfo start)
    {
        int count = start.Environment.TryGetValue("GIT_CONFIG_COUNT", out string? given) && int.TryParse(given, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
        start.Environment[$"GIT_CONFIG_KEY_{count}"] = "safe.bareRepository";
        start.Environment[$"GIT_CONFIG_VALUE_{count}"] = "explicit";
        start.Environment["GIT_CONFIG_COUNT"] = (count + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public void BlockGit(ProcessStartInfo start)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PromptException(PromptFailureKind.Unsupported, "A confined workspace cannot be worked in on Windows.");
        }

        Block(start, bin, "git");
    }

    /// <inheritdoc />
    public void BlockGitHub(ProcessStartInfo start)
    {
        // A script cannot stand in for gh.exe, which is in a folder of its own there.
        if (OperatingSystem.IsWindows())
        {
            start.Environment["PATH"] = string.Join(Path.PathSeparator, (start.Environment.TryGetValue("PATH", out string? found) ? found ?? string.Empty : string.Empty).Split(Path.PathSeparator).Where(entry => !File.Exists(Path.Combine(entry.Trim('"'), "gh.exe"))));
            return;
        }

        Block(start, Path.Combine(Path.GetDirectoryName(bin)!, "alone"), "gh");
    }

    private void Block(ProcessStartInfo start, string place, string program)
    {
        lock (writing)
        {
            string file = Path.Combine(place, program);

            if (!File.Exists(file) && !OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(place);
                string made = $"{file}.{Guid.NewGuid():N}";
                File.WriteAllText(made, "#!/bin/sh\nexit 128\n");
                File.SetUnixFileMode(made, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.Move(made, file, true);
            }
        }

        // An empty entry would be the working folder.
        start.Environment["PATH"] = start.Environment.TryGetValue("PATH", out string? found) && !string.IsNullOrEmpty(found) ? $"{place}{Path.PathSeparator}{found}" : place;
    }
}
