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
    /// <param name="cancellation">Cancels the wait for Codex.</param>
    /// <returns>The catalog's file, or <see langword="null" /> when no catalog was to be had.</returns>
    Task<string?> WriteCatalog(string codexHome, string command, IToolVariables variables, CancellationToken cancellation = default);

    /// <summary>
    /// Gets where the folder is, without making it.
    /// </summary>
    /// <param name="codexHome">The folder Codex normally keeps its state in.</param>
    /// <returns>The folder Codex is started with.</returns>
    string Folder(string codexHome);
}

/// <summary>
/// The default <see cref="ICodexHome" />.
/// </summary>
/// <param name="linker">Makes the links, or <see langword="null" /> for the usual way.</param>
internal sealed class CodexHome(ILinkMaker? linker = null) : ICodexHome
{
    private readonly ILinkMaker linker = linker ?? new LinkMaker();

    private readonly ITurnRunner turns = new TurnRunner();

    private readonly string[] kept = ["auth.json", "sessions", "models_cache.json", "AGENTS.md"];

    private readonly string[] dropped = ["config.toml", "hooks.json"];

    private readonly string[] tools = ["apply_patch_tool_type", "tool_mode", "multi_agent_version"];

    private readonly TimeSpan wait = TimeSpan.FromSeconds(10);

    private readonly Lock linking = new();

    private readonly SemaphoreSlim writing = new(1, 1);

    /// <inheritdoc />
    public string Prepare(string codexHome)
    {
        string home = Folder(codexHome);

        lock (linking)
        {
            Directory.CreateDirectory(home);
            Directory.CreateDirectory(Path.Combine(codexHome, "sessions"));

            foreach (string name in dropped)
            {
                File.Delete(Path.Combine(home, name));
            }

            foreach (string name in kept)
            {
                Link(Path.Combine(home, name), Path.GetFullPath(Path.Combine(codexHome, name)), name);
            }
        }

        return home;
    }

    /// <inheritdoc />
    public async Task<string?> WriteCatalog(string codexHome, string command, IToolVariables variables, CancellationToken cancellation = default)
    {
        // Codex stores what it knows of the models in its state folder, the one it is started with when the user's own had none.
        JsonArray? models = Models(await Read(Path.Combine(codexHome, "models_cache.json"), cancellation)) ?? Models(await Read(Path.Combine(Folder(codexHome), "models_cache.json"), cancellation)) ?? Models(await Bundled(command, codexHome, variables, cancellation));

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

        await writing.WaitAsync(cancellation);

        try
        {
            if (await Read(path, cancellation) != content)
            {
                Directory.CreateDirectory(Folder(codexHome));
                string made = $"{path}.{Guid.NewGuid():N}";
                await File.WriteAllTextAsync(made, content, CancellationToken.None);
                File.Move(made, path, true);
            }
        }
        finally
        {
            writing.Release();
        }

        return path;
    }

    /// <inheritdoc />
    public string Folder(string codexHome)
        => Path.Combine(codexHome, "liveai");

    // Where links are refused the folder holds copies, which Codex writes a renewed sign in to.
    private void Link(string path, string target, string name)
    {
        FileInfo own = new(path);

        if (own.LinkTarget is { } linked && linked == target)
        {
            return;
        }

        bool copied = own.Exists && own.LinkTarget is null;

        if (!Path.Exists(target))
        {
            // Codex stores its own list of models here when the user's folder has none.
            if (copied && name != "models_cache.json")
            {
                own.Delete();
            }

            return;
        }

        if (copied && name == "auth.json" && linker.Copies && own.LastWriteTimeUtc > File.GetLastWriteTimeUtc(target))
        {
            File.Copy(path, target, true);
            return;
        }

        if (OperatingSystem.IsWindows() && Directory.Exists(path))
        {
            Directory.Delete(path);
        }
        else if (own.LinkTarget is not null || own.Exists)
        {
            File.Delete(path);
        }

        try
        {
            if (Directory.Exists(target))
            {
                linker.LinkFolder(path, target);
            }
            else
            {
                linker.LinkFile(path, target);
            }
        }
        catch (IOException) when (new FileInfo(path).LinkTarget == target)
        {
            // Another session that starts at the same time, here or in another program, made it just now.
        }
    }

    private async Task<string?> Read(string path, CancellationToken cancellation = default)
        => File.Exists(path) ? await File.ReadAllTextAsync(path, cancellation) : null;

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

    private async Task<string?> Bundled(string command, string codexHome, IToolVariables variables, CancellationToken cancellation = default)
    {
        ProcessStartInfo start = new(command) { WorkingDirectory = Path.GetTempPath() };

        foreach (string argument in (string[])["debug", "models", "--bundled"])
        {
            start.ArgumentList.Add(argument);
        }

        variables.Remove(start);
        start.Environment["CODEX_HOME"] = codexHome;
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(wait);

        try
        {
            return string.Join('\n', await turns.Exchange("Codex", start, [], true, limit.Token).ToListAsync(limit.Token));
        }
        catch (PromptException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return null;
        }
    }
}
