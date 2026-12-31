namespace Markwardt.LiveAi;

/// <summary>
/// Creates, loads, deletes and tests the sessions of one command line tool, and chooses the model the sessions run on.
/// </summary>
internal interface IPromptToolService
{
    /// <summary>
    /// Gets the engine that drives the service's tool.
    /// </summary>
    IPromptEngine Engine { get; }

    /// <summary>
    /// Finds what runs a helper on the provider of a setup, which may be another than this service's.
    /// </summary>
    /// <param name="setup">The setup of the helper.</param>
    /// <returns>The route.</returns>
    /// <exception cref="ArgumentException">The setup cannot be run.</exception>
    /// <exception cref="PromptSessionException">The service was made without access to other providers.</exception>
    PromptHelperRoute Route(PromptSetup setup);

    /// <summary>
    /// Creates a session and stores it under a new identifier. The tool's own session starts with the first prompt.
    /// </summary>
    /// <param name="options">The API key and the workspace, or <see langword="null" /> for the configured sign in and a workspace folder the library makes.</param>
    /// <param name="cancellation">Cancels the creation.</param>
    /// <returns>The new session, which the caller disposes.</returns>
    /// <exception cref="DirectoryNotFoundException">The workspace folder does not exist.</exception>
    Task<IPromptSession> Create(PromptToolServiceOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Loads a stored session so that it continues the same conversation.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <param name="options">The API key, or <see langword="null" /> for the configured sign in.</param>
    /// <param name="cancellation">Cancels the load.</param>
    /// <returns>The session, which the caller disposes.</returns>
    /// <exception cref="ArgumentException">The session was made with another tool, or a workspace path is given.</exception>
    /// <exception cref="PromptSessionNotFoundException">There is no such session, or the tool no longer has its conversation.</exception>
    Task<IPromptSession> Load(string id, PromptToolServiceOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Lists the stored sessions of the service's tool, the most recently loaded first.
    /// </summary>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The sessions.</returns>
    Task<IReadOnlyList<PromptSessionInfo>> List(CancellationToken cancellation = default);

    /// <summary>
    /// Deletes a stored session for good: the link, the tool's conversation and the workspace folder the library made for it.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <param name="cancellation">Cancels the deletion.</param>
    /// <returns><see langword="true" /> when the session was there and is gone.</returns>
    /// <exception cref="ArgumentException">The session was made with another tool.</exception>
    Task<bool> Delete(string id, CancellationToken cancellation = default);

    /// <summary>
    /// Moves a stored session to another workspace folder without loading it, bringing the tool's conversation along where the tool keeps it by folder.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <param name="workspacePath">The existing folder that becomes the session's workspace.</param>
    /// <param name="cancellation">Cancels the move.</param>
    /// <exception cref="PromptSessionNotFoundException">There is no such session.</exception>
    /// <exception cref="ArgumentException">The session was made with another tool.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="PromptSessionException">The conversation could not be brought to the folder.</exception>
    Task Move(string id, string workspacePath, CancellationToken cancellation = default);

    /// <summary>
    /// Finds out whether the tool is usable, and how much of the subscription is used where the tool says.
    /// </summary>
    /// <param name="apiKey">The API key to try, or <see langword="null" /> for the configured sign in.</param>
    /// <param name="cancellation">Cancels the test.</param>
    /// <returns>The result, which says why when the tool is not usable.</returns>
    Task<PromptTestResult> Test(string? apiKey = null, CancellationToken cancellation = default);

    /// <summary>
    /// Chooses the model a session asks for, by name or by capability, among the ones the tool offers, and the settings that fit its effort.
    /// </summary>
    /// <param name="request">What is asked for.</param>
    /// <param name="apiKey">The API key the tool is used with, or <see langword="null" /> for the configured sign in.</param>
    /// <param name="cancellation">Cancels the choice.</param>
    /// <returns>The model, its settings and what to say about the choice.</returns>
    /// <exception cref="PromptSessionException">The tool offers no usable model.</exception>
    Task<PromptModelSelection> Select(PromptModelRequest request, string? apiKey = null, CancellationToken cancellation = default);

    /// <summary>
    /// Lists the models that can be asked for by name.
    /// </summary>
    /// <param name="apiKey">The API key the tool is used with, or <see langword="null" /> for the configured sign in.</param>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The models, which are the ones the library knows when the tool could not be asked.</returns>
    Task<IReadOnlyList<PromptModelChoice>> ListModels(string? apiKey = null, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class PromptToolService : IPromptToolService
{
    private readonly IPromptEngine engine;

    private readonly IPromptSessionStore store;

    private readonly IPromptSessionOpener opener;

    private readonly ITurnRunner runner;

    private readonly TimeProvider time;

    private readonly Func<PromptSetup, PromptHelperRoute>? routes;

    private readonly Dictionary<string, (DateTimeOffset Listed, IReadOnlyList<PromptModel> Models)> listed = [];

    private readonly SemaphoreSlim listing = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptToolService" /> class.
    /// </summary>
    /// <param name="engine">The tool the sessions run on.</param>
    /// <param name="store">Keeps the stored sessions.</param>
    /// <param name="opener">Makes the session objects.</param>
    /// <param name="runner">Runs the engine's processes.</param>
    /// <param name="time">The clock that dates the sessions and ages the list of models, or <see langword="null" /> for the system's.</param>
    /// <param name="routes">Finds what runs a helper of a setup, or <see langword="null" /> for a service that stands alone.</param>
    public PromptToolService(IPromptEngine engine, IPromptSessionStore store, IPromptSessionOpener opener, ITurnRunner runner, TimeProvider? time = null, Func<PromptSetup, PromptHelperRoute>? routes = null)
    {
        this.routes = routes;
        this.time = time ?? TimeProvider.System;
        this.engine = engine;
        this.store = store;
        this.opener = opener;
        this.runner = runner;
    }

    /// <summary>
    /// Gets or sets how long a list of models is kept.
    /// </summary>
    internal TimeSpan ModelsLifetime { get; init; } = TimeSpan.FromMinutes(1);

    /// <inheritdoc />
    public IPromptEngine Engine => engine;

    /// <inheritdoc />
    public PromptHelperRoute Route(PromptSetup setup)
        => routes?.Invoke(setup) ?? throw new PromptSessionException("This session cannot start helpers with a setup of their own.");

    /// <inheritdoc />
    public async Task<IPromptSession> Create(PromptToolServiceOptions? options = null, CancellationToken cancellation = default)
    {
        string? apiKey = options?.ApiKey;
        string? workspacePath = options?.WorkspacePath;
        Guid id = Guid.NewGuid();
        string? workspace = workspacePath is null ? null : Path.GetFullPath(workspacePath);
        string folder = store.GetWorkspaceFolder(id);

        if (workspace is null)
        {
            Directory.CreateDirectory(folder);
        }
        else if (!Directory.Exists(workspace))
        {
            throw new DirectoryNotFoundException($"The workspace folder '{workspacePath}' does not exist.");
        }

        PromptSessionLink link = new() { Id = id, LastLoaded = time.GetUtcNow(), Provider = engine.Provider, WorkingFolder = workspace ?? folder, WorkspacePath = workspace, Setup = options?.Setup };

        if (options?.Environment is { } environment)
        {
            link = link with { Capability = environment.Capability, Effort = environment.Effort, IsShellAllowed = environment.IsShellAllowed, IsSystemAccessAllowed = environment.IsSystemAccessAllowed, IsWebAllowed = environment.IsWebAllowed, IsImageGenerationAllowed = environment.IsImageGenerationAllowed, Instructions = environment.Instructions, Storage = environment.Storage };
        }

        try
        {
            await store.Save(link, cancellation);
            return opener.Open(link, this, engine, apiKey);
        }
        catch
        {
            if (workspace is null && Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }

            throw;
        }
    }

    /// <inheritdoc />
    public async Task<IPromptSession> Load(string id, PromptToolServiceOptions? options = null, CancellationToken cancellation = default)
    {
        if (options?.WorkspacePath is not null)
        {
            throw new ArgumentException("A loaded session keeps the workspace it was stored with; use Move to change it.", nameof(options));
        }

        PromptSessionLink record = Guid.TryParse(id, out Guid guid) && await store.Find(guid, cancellation) is { } found ? found : throw new PromptSessionNotFoundException(id);
        Check(record, id);

        if ((record.AiSessionId ?? record.ForkedFrom) is { } origin && !engine.HasSession(origin))
        {
            throw new PromptSessionNotFoundException(id, $"The {engine.Identifier} session of session {id} no longer exists. If the tool was given another configuration folder than the one that made the session, load it with that folder; otherwise delete the session.");
        }

        if (record.WorkspacePath is null)
        {
            Directory.CreateDirectory(record.WorkingFolder);
        }

        record = record with { LastLoaded = time.GetUtcNow() };
        IPromptSession session = opener.Open(record, this, engine, options?.ApiKey);

        try
        {
            await store.Save(record, cancellation);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return session;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptSessionInfo>> List(CancellationToken cancellation = default)
        => [.. (await store.List(cancellation))
            .Where(link => link.Provider == engine.Provider)
            .Select(link => new PromptSessionInfo { Id = link.Id.ToString("N"), Provider = engine.Provider, LastLoaded = link.LastLoaded, WorkspacePath = link.WorkingFolder })];

    /// <inheritdoc />
    public async Task<bool> Delete(string id, CancellationToken cancellation = default)
    {
        if (!Guid.TryParse(id, out Guid guid) || await store.Find(guid, cancellation) is not { } record)
        {
            return false;
        }

        Check(record, id);

        try
        {
            await DeleteConversations(record, cancellation);

            if (record.WorkspacePath is null && record.WorkingFolder == store.GetWorkspaceFolder(guid) && Directory.Exists(record.WorkingFolder))
            {
                Directory.Delete(record.WorkingFolder, true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PromptSessionException($"The session {id} could not be deleted: {exception.Message}", exception);
        }

        await store.Delete(guid);
        return true;
    }

    /// <inheritdoc />
    public async Task Move(string id, string workspacePath, CancellationToken cancellation = default)
    {
        PromptSessionLink record = Guid.TryParse(id, out Guid guid) && await store.Find(guid, cancellation) is { } found ? found : throw new PromptSessionNotFoundException(id);
        Check(record, id);
        string workspace = Path.GetFullPath(workspacePath);

        if (!Directory.Exists(workspace))
        {
            throw new DirectoryNotFoundException($"The workspace folder '{workspacePath}' does not exist.");
        }

        foreach (PromptSegment segment in record.Segments.Where(segment => segment.Conversation is not null).DistinctBy(segment => (segment.Provider, segment.Conversation)))
        {
            IPromptEngine held = EngineOf(segment);

            // An earlier conversation that the tool has lost must not keep the session from being moved.
            if (segment == record.Current || held.HasSession(segment.Conversation!))
            {
                await held.MoveSession(segment.Conversation!, workspace, cancellation);
            }
        }

        await store.Save(record with { WorkingFolder = workspace, WorkspacePath = workspace }, cancellation);

        if (record.WorkspacePath is null && record.WorkingFolder != workspace && record.WorkingFolder == store.GetWorkspaceFolder(guid) && Directory.Exists(record.WorkingFolder))
        {
            try
            {
                Directory.Delete(record.WorkingFolder, true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <inheritdoc />
    public async Task<PromptTestResult> Test(string? apiKey = null, CancellationToken cancellation = default)
    {
        Version? version = await engine.ReadVersion(true, cancellation);
        PromptToolSupport? support = engine.Support;
        PromptTestResult result = version is not null && support?.Refusal(engine.Identifier, version) is { } refusal ? Unavailable(new PromptFailure { Kind = PromptFailureKind.ToolMissing, Message = refusal, Code = "unsupported_version", IsRetryable = false }) : await Answers(apiKey, cancellation);
        return result with { Version = version, LowestVersion = support?.Lowest, TestedVersion = support?.Tested };
    }

    private async Task<PromptTestResult> Answers(string? apiKey, CancellationToken cancellation)
    {
        IPromptLimit limit = new PromptLimit();

        try
        {
            await foreach (PromptEngineEvent reported in Trial("Reply with the digit 1.", apiKey, cancellation))
            {
                if (limit.Apply(reported) is not { } output)
                {
                    continue;
                }

                // The tool would go on retrying something no retry helps with.
                if (output.Event is PromptRetryEvent retry && retry.Failure.Kind.EndsRetrying)
                {
                    return Unavailable(retry.Failure);
                }

                switch (output.Kind)
                {
                    case PromptEngineEventKind.Failed:
                        return Unavailable(output.Cause);
                    case PromptEngineEventKind.Finished:
                        return new PromptTestResult { IsAvailable = true, Windows = await Windows(cancellation) };
                }
            }
        }
        catch (PromptSessionException exception)
        {
            return Unavailable(exception.Failure);
        }

        return Unavailable(new PromptFailure { Kind = PromptFailureKind.Unknown, Message = $"{engine.Identifier} ended without answering." });
    }

    private async IAsyncEnumerable<PromptEngineEvent> Trial(string prompt, string? apiKey, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        if (!engine.TestsThroughProcess)
        {
            await foreach (PromptEngineEvent output in runner.Run(engine, await engine.CreateTestStart(apiKey, cancellation), prompt, cancellation))
            {
                yield return output;
            }

            yield break;
        }

        PromptEngineStart given = await engine.CreateTest(apiKey, cancellation);
        await using IPromptProcess process = runner.Open(engine, engine.CreatePersistentStart(given), given);

        await foreach (PromptEngineEvent output in process.Run(new PromptInput { Text = prompt, Model = given.Model ?? string.Empty, Settings = given.Settings }, cancellation))
        {
            yield return output;
        }
    }

    /// <inheritdoc />
    public async Task<PromptModelSelection> Select(PromptModelRequest request, string? apiKey = null, CancellationToken cancellation = default)
    {
        (IReadOnlyList<PromptModel> models, bool listedByTool) = await Known(apiKey, cancellation);

        if (models.Count == 0)
        {
            throw new PromptSessionException($"{engine.Identifier} offers no model. Check that it is installed and signed in.");
        }

        List<string> notes = [];
        PromptModel? model = null;
        PromptModelChoice? latest = null;

        PromptCapability capability = request.Model.Capability;

        if (request.Model.Name is { } name)
        {
            IReadOnlyList<PromptModelChoice> choices = models.ToChoices(engine.Provider);

            if (choices.Named(name) is { } found)
            {
                (PromptModelChoice choice, PromptModelVersion? version) = found;

                if (request.Model.Version is { } number)
                {
                    version = choice.Versions.FirstOrDefault(candidate => candidate.Number == number);

                    if (version is null)
                    {
                        notes.Add($"{choice.Name} {number} is not offered{(listedByTool ? " any more" : " right now")}, so the latest {choice.Name}{(choice.Latest.Number is { } newest ? $" ({newest})" : string.Empty)} is used.");
                    }
                }

                if (version is null && listedByTool)
                {
                    latest = choice;
                }

                model = Find(models, (version ?? choice.Latest).ModelId, choice.Latest.ModelId);
            }

            if (model is null)
            {
                model = ForCapability(models, capability, listedByTool, notes);
                notes.Add($"The model '{name}' is not offered{(listedByTool ? " any more" : " right now")}, so {(string.IsNullOrWhiteSpace(model.Name) ? model.Id : model.Name)} is used.");
            }
        }

        model ??= ForCapability(models, capability, listedByTool, notes);
        IReadOnlyDictionary<string, string>? overrides = engine.ModelOverrides(capability);

        return new PromptModelSelection
        {
            Model = model,
            Settings = request.Effort.Level is { } level ? model.SettingsFor(level, overrides) : model.SettingsFor(request.Effort.Effort ?? PromptEffort.High, overrides),
            Latest = latest?.Id,
            LatestName = latest?.Name,
            LatestVersion = latest?.Latest.Number,
            Notes = notes
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptModelChoice>> ListModels(string? apiKey = null, CancellationToken cancellation = default)
        => (await Known(apiKey, cancellation)).Models.ToChoices(engine.Provider);

    private async Task<(IReadOnlyList<PromptModel> Models, bool Listed)> Known(string? apiKey, CancellationToken cancellation)
    {
        IReadOnlyList<PromptModel> models = (await Models(apiKey, false, cancellation)).Models;
        return models.Count > 0 ? (models, true) : (engine.FallbackModels ?? [], false);
    }

    // A local setup names the models it runs, so a missing one fails instead of loading another; for the other tools the names only steer the choice.
    private PromptModel ForCapability(IReadOnlyList<PromptModel> models, PromptCapability capability, bool listedByTool, List<string> notes)
    {
        string? preferred = engine.PreferredModels?.For(capability);

        if (preferred is null || engine.Provider == PromptProvider.Local)
        {
            return engine.Provider == PromptProvider.Local ? models.ChooseFor(capability, preferred) : Choosable(models).ChooseFor(capability, preferred);
        }

        if (models.ToChoices(engine.Provider).Named(preferred) is { } found && Find(models, (found.Version ?? found.Choice.Latest).ModelId, found.Choice.Latest.ModelId) is { } named)
        {
            return named;
        }

        PromptModel chosen = Choosable(models).ChooseFor(capability);
        notes.Add($"The model '{preferred}' set for {capability} capability is not offered{(listedByTool ? string.Empty : " right now")}, so {(string.IsNullOrWhiteSpace(chosen.Name) ? chosen.Id : chosen.Name)} is used.");
        return chosen;
    }

    private IReadOnlyList<PromptModel> Choosable(IReadOnlyList<PromptModel> models)
        => models.Where(model => !engine.IsPassedOver(model)).ToList() is { Count: > 0 } left ? left : models;

    // A version that another model stands for (the one an alias resolves to) is not listed by itself, so it takes what the alias offers.
    private PromptModel? Find(IReadOnlyList<PromptModel> models, string id, string latest)
        => models.FirstOrDefault(model => model.Id == id) ?? (models.FirstOrDefault(model => model.Id == latest) is { } alias ? alias with { Id = id, Name = null } : null);

    private async Task<(IReadOnlyList<PromptModel> Models, bool Cached)> Models(string? apiKey, bool fresh, CancellationToken cancellation)
    {
        string key = apiKey is null ? string.Empty : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));
        await listing.WaitAsync(cancellation);

        try
        {
            DateTimeOffset now = time.GetUtcNow();

            if (!fresh && listed.TryGetValue(key, out (DateTimeOffset Listed, IReadOnlyList<PromptModel> Models) known) && now - known.Listed < ModelsLifetime)
            {
                return (known.Models, true);
            }

            IReadOnlyList<PromptModel> models = await engine.GetModels(apiKey, cancellation);

            if (models.Count > 0)
            {
                listed[key] = (now, models);
            }
            else
            {
                listed.Remove(key);
            }

            return (models, false);
        }
        finally
        {
            listing.Release();
        }
    }

    private async Task<IReadOnlyList<PromptWindow>?> Windows(CancellationToken cancellation)
    {
        try
        {
            return await engine.GetWindows(cancellation);
        }
        catch (PromptSessionException)
        {
            return null;
        }
    }

    private PromptTestResult Unavailable(PromptFailure failure)
        => new() { IsAvailable = false, Failure = failure };

    private IPromptEngine EngineOf(PromptSegment segment)
        => segment.Provider == engine.Provider ? engine : Route(segment.Setup ?? throw new PromptSessionException("The session was stored without the setup of one of the providers it ran on.")).Service.Engine;

    // Every conversation the session had goes with it, except those that another session, such as a fork, still refers to.
    private async Task DeleteConversations(PromptSessionLink record, CancellationToken cancellation)
    {
        List<PromptSegment> found = [.. record.Segments.Concat(record.Retired).Where(segment => segment.AiSessionId is not null).DistinctBy(segment => (segment.Provider, segment.AiSessionId))];

        if (found.Count == 0)
        {
            return;
        }

        // A branch a tool has yet to make only refers to the conversation it is made from, which is deleted with its session as ever.
        HashSet<string> kept = [.. (await store.List(cancellation) ?? []).Where(other => other.Id != record.Id).SelectMany(other => other.Segments.Concat(other.Retired).Select(segment => segment.AiSessionId).Concat(other.Earlier.Select(segment => segment.ForkedFrom))).OfType<string>()];

        foreach (PromptSegment segment in found.Where(segment => !kept.Contains(segment.AiSessionId!)))
        {
            await EngineOf(segment).DeleteSession(segment.AiSessionId!, cancellation);
        }
    }

    private void Check(PromptSessionLink record, string id)
    {
        if (record.Provider != engine.Provider)
        {
            throw new ArgumentException($"The session {id} was made with {record.Provider}, not with {engine.Provider}.", nameof(id));
        }
    }
}
