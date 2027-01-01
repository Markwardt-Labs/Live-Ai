namespace Markwardt.LiveAi;

/// <summary>
/// The state folder the library starts Copilot with, inside the user's own, which knows the accounts of the user's sign in and holds none of their settings.
/// </summary>
internal interface ICopilotHome
{
    /// <summary>
    /// Makes the folder.
    /// </summary>
    /// <param name="userHome">The folder Copilot normally keeps its state in.</param>
    /// <returns>The folder to start Copilot with.</returns>
    string Prepare(string userHome);

    /// <summary>
    /// Gets where the folder is, without making it.
    /// </summary>
    /// <param name="userHome">The folder Copilot normally keeps its state in.</param>
    /// <returns>The folder Copilot is started with.</returns>
    string Folder(string userHome);
}

/// <summary>
/// The default <see cref="ICopilotHome" />.
/// </summary>
internal sealed class CopilotHome : ICopilotHome
{
    // What Copilot would load tools, instructions or hooks from.
    private readonly string[] files = ["mcp-config.json", "copilot-instructions.md", "providers.json", "lsp-config.json", "permissions-config.json"];

    private readonly string[] folders = ["hooks", "instructions", "agents", "skills", "installed-plugins", "extensions"];

    private readonly ICopilotSignInFile signIn = new CopilotSignInFile();

    private readonly Lock writing = new();

    /// <inheritdoc />
    public string Folder(string userHome) => Path.Combine(userHome, "liveai");

    /// <inheritdoc />
    public string Prepare(string userHome)
    {
        string home = Folder(userHome);

        lock (writing)
        {
            Directory.CreateDirectory(home);

            foreach (string name in files)
            {
                File.Delete(Path.Combine(home, name));
            }

            foreach (string name in folders.Where(name => Directory.Exists(Path.Combine(home, name))))
            {
                Directory.Delete(Path.Combine(home, name), true);
            }

            signIn.Copy(userHome, home);
        }

        return home;
    }
}
