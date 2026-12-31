namespace Markwardt.LiveAi;

/// <summary>
/// The state folder the library starts Codex with, which keeps the sign-in and the conversations of the user's own and none of its settings, and the model catalog that leaves Codex without tools of its own.
/// </summary>
internal interface ICodexHome
{
    /// <summary>
    /// Makes the folder, inside the user's own.
    /// </summary>
    /// <param name="codexHome">The folder Codex normally keeps its state in.</param>
    /// <returns>The folder to start Codex with.</returns>
    string Prepare(string codexHome);

    /// <summary>
    /// Writes the catalog of the models Codex knows with the tools each of them brings taken away, such as the one that patches files and the one that runs code.
    /// </summary>
    /// <param name="codexHome">The folder Codex normally keeps its state in.</param>
    /// <param name="command">The command that starts Codex, asked for its own catalog when it has stored none yet.</param>
    /// <param name="variables">The variables of the application that Codex is not given.</param>
    /// <returns>The catalog's file, or <see langword="null" /> when no catalog was to be had.</returns>
    string? WriteCatalog(string codexHome, string command, IToolVariables variables);
}

/// <summary>
/// The default <see cref="ICodexHome" />.
/// </summary>
internal sealed class CodexHome : ICodexHome
{
    private readonly string[] kept = ["auth.json", "sessions", "models_cache.json", "AGENTS.md"];

    private readonly string[] dropped = ["config.toml", "hooks.json"];

    private readonly string[] tools = ["apply_patch_tool_type", "tool_mode", "multi_agent_version"];

    private readonly TimeSpan wait = TimeSpan.FromSeconds(10);

    private readonly Lock writing = new();

    /// <inheritdoc />
    public string Prepare(string codexHome)
    {
        string home = Folder(codexHome);

        lock (writing)
        {
            Directory.CreateDirectory(home);
            Directory.CreateDirectory(Path.Combine(codexHome, "sessions"));

            foreach (string name in dropped)
            {
                File.Delete(Path.Combine(home, name));
            }

            foreach (string name in kept)
            {
                string target = Path.GetFullPath(Path.Combine(codexHome, name));
                FileInfo link = new(Path.Combine(home, name));

                if (link.LinkTarget == target || !Path.Exists(target))
                {
                    continue;
                }

                File.Delete(link.FullName);
                File.CreateSymbolicLink(link.FullName, target);
            }
        }

        return home;
    }

    /// <inheritdoc />
    public string? WriteCatalog(string codexHome, string command, IToolVariables variables)
    {
        // Codex stores what it knows of the models in its state folder, the one it is started with when the user's own had none.
        JsonArray? models = Models(Read(Path.Combine(codexHome, "models_cache.json"))) ?? Models(Read(Path.Combine(Folder(codexHome), "models_cache.json"))) ?? Models(Bundled(command, codexHome, variables));

        if (models is null)
        {
            return null;
        }

        foreach (JsonObject model in models.OfType<JsonObject>())
        {
            foreach (string tool in tools)
            {
                model.Remove(tool);
            }

            model["shell_type"] = "disabled";
            model["supports_search_tool"] = false;
            model["experimental_supported_tools"] = new JsonArray();
        }

        string content = new JsonObject { ["models"] = models.DeepClone() }.ToJsonString();
        string path = Path.Combine(Folder(codexHome), "catalog.json");

        lock (writing)
        {
            if (Read(path) != content)
            {
                Directory.CreateDirectory(Folder(codexHome));
                string made = $"{path}.{Guid.NewGuid():N}";
                File.WriteAllText(made, content);
                File.Move(made, path, true);
            }
        }

        return path;
    }

    private string Folder(string codexHome) => Path.Combine(codexHome, "liveai");

    private string? Read(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    private JsonArray? Models(string? catalog)
    {
        try
        {
            return catalog is not null && JsonNode.Parse(catalog) is JsonObject root && root["models"] is JsonArray { Count: > 0 } models ? models : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string? Bundled(string command, string codexHome, IToolVariables variables)
    {
        ProcessStartInfo start = new(command) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };

        foreach (string argument in (string[])["debug", "models", "--bundled"])
        {
            start.ArgumentList.Add(argument);
        }

        variables.Remove(start);
        start.Environment["CODEX_HOME"] = codexHome;

        try
        {
            using Process? process = Process.Start(start);

            if (process is null)
            {
                return null;
            }

            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(wait) || !output.Wait(wait))
            {
                process.Kill(true);
                return null;
            }

            return output.Result;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
