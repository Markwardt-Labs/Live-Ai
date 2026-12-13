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
    /// <exception cref="PromptSessionException">The computer cannot be protected this way.</exception>
    void BlockGit(ProcessStartInfo start);

    /// <summary>
    /// Keeps git from taking a folder laid out as a bare repository for one it should work in. The files of such a folder are ordinary files, so an AI that only writes files could make one, with settings that name a program.
    /// </summary>
    /// <param name="start">What will be started.</param>
    void RefuseBareRepositories(ProcessStartInfo start);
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
            throw new PromptSessionException("A confined workspace cannot be worked in on Windows.");
        }

        lock (writing)
        {
            string git = Path.Combine(bin, "git");

            if (!File.Exists(git))
            {
                Directory.CreateDirectory(bin);
                string made = $"{git}.{Guid.NewGuid():N}";
                File.WriteAllText(made, "#!/bin/sh\nexit 128\n");
                File.SetUnixFileMode(made, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.Move(made, git, true);
            }
        }

        start.Environment["PATH"] = $"{bin}{Path.PathSeparator}{start.Environment["PATH"]}";
    }
}
