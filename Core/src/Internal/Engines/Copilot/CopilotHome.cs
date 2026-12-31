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
    private readonly string[] files = ["mcp-config.json", "settings.json", "copilot-instructions.md", "providers.json", "lsp-config.json", "permissions-config.json"];

    private readonly string[] folders = ["hooks", "instructions", "agents", "skills", "installed-plugins", "extensions"];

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

            SignIn(Path.Combine(userHome, "config.json"), Path.Combine(home, "config.json"));
        }

        return home;
    }

    // The accounts Copilot is signed in with are listed in its settings file; their tokens are in the system's keychain, or in the same file where there is none.
    private void SignIn(string source, string target)
    {
        if (Read(source) is not { } user)
        {
            return;
        }

        JsonObject own = Read(target) ?? [];
        bool changed = false;

        foreach ((string key, JsonNode? value) in user.Where(entry => entry.Key is "loggedInUsers" or "lastLoggedInUser" || entry.Key.Contains("token", StringComparison.OrdinalIgnoreCase)))
        {
            if (!JsonNode.DeepEquals(own[key], value))
            {
                own[key] = value?.DeepClone();
                changed = true;
            }
        }

        if (!changed)
        {
            return;
        }

        string made = $"{target}.{Guid.NewGuid():N}";
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (StreamWriter writer = new(made, options))
        {
            writer.Write(own.ToJsonString());
        }

        File.Move(made, target, true);
    }

    // The file begins with comment lines.
    private JsonObject? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path), null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
