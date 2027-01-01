namespace Markwardt.LiveAi;

/// <summary>
/// Keeps <see cref="PromptSessionLink" />s so that sessions outlive the process that created them.
/// </summary>
internal interface IPromptSessionStore
{
    /// <summary>
    /// Gets the full path of the folder everything of the library is in, or <see langword="null" /> when there is none.
    /// </summary>
    string? DataFolder { get; }

    /// <summary>
    /// Gets the locks that see to it that a stored session is open once.
    /// </summary>
    IPromptSessionLocks Locks { get; }

    /// <summary>
    /// Writes a link, replacing any stored under the same identifier. When the file still has an older layout, a copy of it is kept beside it.
    /// </summary>
    /// <param name="link">The link to store.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once the link is stored.</returns>
    Task Save(PromptSessionLink link, CancellationToken cancellation = default);

    /// <summary>
    /// Reads the link stored under an identifier, without writing anything: a file with an older layout is upgraded in memory.
    /// </summary>
    /// <param name="id">The identifier the library gave the session.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The link, or <see langword="null" /> when none is stored.</returns>
    /// <exception cref="PromptException">The stored link is unreadable.</exception>
    Task<PromptSessionLink?> Find(Guid id, CancellationToken cancellation = default);

    /// <summary>
    /// Reads every stored link, the most recently loaded first, without writing anything. A link that is unreadable is left out, which is reported and which the result tells.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The links, those of temporary sessions among them.</returns>
    Task<PromptStoredSessions> List(CancellationToken cancellation = default);

    /// <summary>
    /// Deletes the link stored under an identifier, if any.
    /// </summary>
    /// <param name="id">The identifier the library gave the session.</param>
    /// <returns>A task that completes once the link is gone.</returns>
    Task Delete(Guid id);

    /// <summary>
    /// Gets the full path of the folder a session works in when its caller gave it none, which is inside the data folder and named after the session. The folder is not made.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <returns>The path.</returns>
    string GetWorkspaceFolder(Guid id);

    /// <summary>
    /// Gets the full path of the folder of a session's storage, which the files of its session storage move to when they do not fit in memory and which holds its temporary folder. It is inside the data folder and named after the session. The folder is not made. The first call also starts to remove what sessions that ended without cleaning up left behind, which it does not wait for.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <returns>The path, or <see langword="null" /> when the files of the session stay in memory.</returns>
    string? GetStorageFolder(Guid id);
}

/// <inheritdoc />
/// <param name="folder">The folder that holds the stored sessions, or <see langword="null" /> for <c>Markwardt.LiveAi</c> in the local application data folder.</param>
/// <param name="logger">The caller's logger, or <see langword="null" /> for none.</param>
internal sealed class PromptSessionStore(string? folder, ILogger? logger = null) : IPromptSessionStore
{
    private readonly string root = Path.GetFullPath(folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Markwardt.LiveAi"));

    private readonly IPromptLog log = new PromptLog(logger);

    private readonly SessionJson json = SessionJson.Stored;

    private readonly IPromptSessionMigration migration = new PromptSessionMigration();

    private readonly object sweeping = new();

    private Task? swept;

    /// <inheritdoc />
    public string? DataFolder => root;

    /// <inheritdoc />
    public IPromptSessionLocks Locks => field ??= new PromptSessionLocks(Path.Combine(root, "Locks"), log.StorageProblem);

    /// <summary>
    /// Gets the removal of what earlier sessions left, which the first session starts.
    /// </summary>
    internal Task Swept
    {
        get
        {
            lock (sweeping)
            {
                return swept ?? Task.CompletedTask;
            }
        }
    }

    private string Sessions => Path.Combine(root, "Sessions");

    /// <inheritdoc />
    public async Task Save(PromptSessionLink link, CancellationToken cancellation = default)
    {
        Directory.CreateDirectory(Sessions);
        string path = PathOf(link.Id);
        JsonObject content = json.Write(link with { Version = migration.Version });
        await Preserve(path, content, cancellation);
        await Write(path, content.ToJsonString(json.Options), cancellation);
    }

    /// <inheritdoc />
    public async Task<PromptSessionLink?> Find(Guid id, CancellationToken cancellation = default)
    {
        string path = PathOf(id);

        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await Read(path, cancellation);
        }
        catch (JsonException exception)
        {
            throw new PromptException($"The stored session {id} is unreadable: {exception.Message}");
        }
        catch (PromptException exception)
        {
            throw new PromptException($"The stored session {id} is unreadable: {exception.Message}");
        }
    }

    /// <inheritdoc />
    public async Task<PromptStoredSessions> List(CancellationToken cancellation = default)
    {
        List<PromptSessionLink> links = [];
        bool isComplete = true;

        if (!Directory.Exists(Sessions))
        {
            return new PromptStoredSessions(links, true);
        }

        foreach (string path in Directory.EnumerateFiles(Sessions, "*.json"))
        {
            try
            {
                links.Add(await Read(path, cancellation));
            }
            catch (FileNotFoundException)
            {
                // Deleted since the folder was read.
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                isComplete = false;
                log.StorageProblem(Path.GetFileNameWithoutExtension(path), $"The stored session cannot be read, so it is not listed: {exception.Message}");
            }
        }

        return new PromptStoredSessions([.. links.OrderByDescending(link => link.LastLoaded).ThenBy(link => link.Id)], isComplete);
    }

    /// <inheritdoc />
    public string GetWorkspaceFolder(Guid id)
        => Path.Combine(root, "Workspaces", id.ToString("N"));

    /// <inheritdoc />
    public string? GetStorageFolder(Guid id)
    {
        lock (sweeping)
        {
            swept ??= Task.Run(() =>
            {
                StoragePool.ClearOrphans(root);
                SessionTemp.ClearOrphans(SessionTemp.SharedFolder);
            });
        }

        return Path.Combine(root, id.ToString("N"));
    }

    /// <inheritdoc />
    public Task Delete(Guid id)
    {
        File.Delete(PathOf(id));
        StoragePool.TryClear(Path.Combine(root, id.ToString("N")));

        if (Directory.Exists(Sessions))
        {
            // What an upgrade kept, and what a write that was cut off left.
            foreach (string beside in Directory.EnumerateFiles(Sessions, $"{id:N}.json.*"))
            {
                File.Delete(beside);
            }
        }

        return Task.CompletedTask;
    }

    private async Task<PromptSessionLink> Read(string path, CancellationToken cancellation)
    {
        JsonObject content = JsonNode.Parse(await File.ReadAllTextAsync(path, cancellation)) as JsonObject ?? throw new PromptException("The file does not hold a session.");
        bool isUpgraded = migration.Upgrade(content) is not null;
        DateTimeOffset written = new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);

        if (content["lastLoaded"] is null)
        {
            content["lastLoaded"] = JsonValue.Create(written);
        }

        if (isUpgraded)
        {
            // Older versions did not note when a session was last used, so it counts as used when something of it was last stored.
            content["lastPrompted"] = JsonValue.Create(written);
        }

        return json.Read(content);
    }

    /// <summary>
    /// Keeps what a write would lose: a copy of a file with an older layout, which older versions of the library can still read, and what a file with the current layout holds that this version does not know.
    /// </summary>
    /// <param name="path">The file that is about to be replaced.</param>
    /// <param name="content">What is about to be written, which gets what is not known.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>A task that completes when the file can be replaced.</returns>
    private async Task Preserve(string path, JsonObject content, CancellationToken cancellation)
    {
        if (!File.Exists(path))
        {
            return;
        }

        JsonObject? stored;

        try
        {
            stored = JsonNode.Parse(await File.ReadAllTextAsync(path, cancellation)) as JsonObject;
        }
        catch (JsonException)
        {
            return;
        }

        if (stored is null)
        {
            return;
        }

        if (migration.Upgrade(stored) is { } from)
        {
            string backup = $"{path}.v{from}.bak";

            if (!File.Exists(backup))
            {
                await Write(backup, await File.ReadAllTextAsync(path, cancellation), cancellation);
            }

            return;
        }

        foreach ((string name, JsonNode? value) in stored)
        {
            if (!content.ContainsKey(name))
            {
                content[name] = value?.DeepClone();
            }
        }
    }

    private async Task Write(string path, string text, CancellationToken cancellation)
    {
        string pending = $"{path}.{Guid.NewGuid():N}.tmp";

        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            await using (StreamWriter writer = new(pending, options))
            {
                await writer.WriteAsync(text.AsMemory(), cancellation);
            }

            File.Move(pending, path, true);
        }
        catch
        {
            // It can hold an API key.
            File.Delete(pending);
            throw;
        }
    }

    private string PathOf(Guid id)
        => Path.Combine(Sessions, $"{id:N}.json");
}
