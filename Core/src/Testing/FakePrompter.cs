namespace Markwardt.LiveAi.Testing;

/// <summary>
/// An <see cref="IPrompter" /> for tests that makes <see cref="FakePromptSession" />s and keeps them in memory, so code that creates, loads, lists, deletes and tests sessions can be tried without a command line tool or a data folder. It makes the same kind of session whatever the setup is for, and records it.
/// </summary>
public sealed class FakePrompter : IPrompter
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FakePrompter" /> class.
    /// </summary>
    /// <param name="environment">The environment, or <see langword="null" /> for a default one.</param>
    public FakePrompter(PromptEnvironment? environment = null)
    {
        Environment = environment ?? new();
        Accounts = new FakePromptAccounts(() => Environment, () => Time ?? TimeProvider.System);
    }

    private readonly object gate = new();

    private readonly List<FakePromptSession> sessions = [];

    private readonly List<FakePromptSession> asked = [];

    private readonly IPending asks = new Pending();

    private readonly List<PromptSetup> tests = [];

    private readonly List<PromptSetup> created = [];

    private readonly Dictionary<string, DateTimeOffset> loaded = [];

    private readonly IProviderDefinition.IFactory definitions = new IProviderDefinition.Factory();

    private readonly ConcurrentDictionary<string, IPromptPlaces> places = new();

    private readonly ConcurrentDictionary<string, FakePromptSession> tempFolders = new(StringComparer.Ordinal);

    private bool disposed;

    private PromptTestResult testResult = new();

    /// <inheritdoc />
    public PromptEnvironment Environment { get; private set; }

    /// <summary>
    /// Gets or sets an action that is called with every session this prompter makes, also the temporary one of each <see cref="Ask" />, before it is used, to script its answers.
    /// </summary>
    public Action<FakePromptSession>? OnCreate { get; set; }

    /// <summary>
    /// Gets or sets the clock the sessions run on and that dates them, or <see langword="null" /> for the system's. Give a <see cref="TimeProvider" /> that the test controls to test code that waits without waiting.
    /// </summary>
    public TimeProvider? Time { get; set; }

    /// <summary>
    /// Gets or sets what <see cref="Test" /> returns for a setup that can be used: the tool is available by default. A setup the library refuses gives a failed result, as it does there.
    /// </summary>
    public PromptTestResult TestResult
    {
        get
        {
            lock (gate)
            {
                return testResult;
            }
        }

        set
        {
            lock (gate)
            {
                testResult = value;
            }
        }
    }

    /// <summary>
    /// Gets the setups <see cref="Test" /> was asked with, in order.
    /// </summary>
    public IReadOnlyList<PromptSetup> Tests
    {
        get
        {
            lock (gate)
            {
                return [.. tests];
            }
        }
    }

    /// <summary>
    /// Gets the setups <see cref="Create" /> was asked with, in order.
    /// </summary>
    public IReadOnlyList<PromptSetup> Created
    {
        get
        {
            lock (gate)
            {
                return [.. created];
            }
        }
    }

    /// <summary>
    /// Gets the temporary sessions of <see cref="Ask" />, one for each question, in order. They are closed once it has returned, and tell what was asked (<see cref="FakePromptSession.Prompts" />) and how (<see cref="FakePromptSession.Setup" />, <see cref="FakePromptSession.Configuration" />).
    /// </summary>
    public IReadOnlyList<FakePromptSession> Asked
    {
        get
        {
            lock (gate)
            {
                return [.. asked];
            }
        }
    }

    /// <summary>
    /// Gets the sessions this prompter made and has not deleted, in the order they were made.
    /// </summary>
    public IReadOnlyList<FakePromptSession> Sessions
    {
        get
        {
            lock (gate)
            {
                return [.. sessions];
            }
        }
    }

    /// <summary>
    /// Gets the accounts, none of which is signed in by default.
    /// </summary>
    public FakePromptAccounts Accounts { get; }

    IPromptAccounts IPrompter.Accounts => Accounts;

    /// <summary>
    /// Gets the tools, all of which are found by default.
    /// </summary>
    public FakePromptTools Tools { get; } = new();

    IPromptTools IPrompter.Tools => Tools;

    /// <summary>
    /// Gets or sets what <see cref="GetWindows" /> returns for a setup without an API key: nothing by default.
    /// </summary>
    public Func<PromptSetup, IReadOnlyList<PromptWindow>> Windows { get; set; } = _ => [];

    /// <summary>
    /// Gets or sets whether <see cref="ListModels(PromptSetup, CancellationToken)" /> reports the models as listed by the tool, as it does by default.
    /// </summary>
    public bool IsModelsFromTool { get; set; } = true;

    /// <summary>
    /// Gets or sets what <see cref="ListModels(PromptSetup, CancellationToken)" /> returns for each tool: nothing by default. Throw a <see cref="PromptException" /> for a server that does not answer.
    /// </summary>
    public Func<PromptSetup, IReadOnlyList<PromptModelChoice>> Models { get; set; } = _ => [];

    /// <summary>
    /// Gets or sets what <see cref="ListModels(PromptImageSetup, CancellationToken)" /> returns for each image service: nothing by default.
    /// </summary>
    public Func<PromptImageSetup, IReadOnlyList<PromptImageModel>> ImageModels { get; set; } = _ => [];

    /// <summary>
    /// Gets or sets what <see cref="Resolve" /> returns: by default the model asked for, or <c>Fake</c> and the capability, at the level asked for.
    /// </summary>
    public Func<PromptSetup, PromptModelTarget, PromptEffortTarget, PromptModelResolution> Resolutions { get; set; } = static (_, model, effort) =>
    {
        string name = model.Name ?? $"Fake {model.Capability}";
        return new PromptModelResolution { ModelId = name, Name = name, EffortLevel = effort.Level ?? $"{effort.Effort}".ToLowerInvariant() };
    };

    /// <summary>
    /// Gets a value indicating whether the prompter was disposed.
    /// </summary>
    public bool IsDisposed
    {
        get
        {
            lock (gate)
            {
                return disposed;
            }
        }
    }

    private DateTimeOffset Now => (Time ?? TimeProvider.System).GetUtcNow();

    /// <summary>
    /// Makes <see cref="Test" /> report that the tool is not available.
    /// </summary>
    /// <param name="error">The reason.</param>
    /// <returns>This prompter, for chaining.</returns>
    public FakePrompter FailTests(string error)
        => FailTests(new PromptFailure { Kind = PromptFailureKind.Unknown, Message = error });

    /// <summary>
    /// Makes <see cref="Test" /> report that the tool is not available, with what an application acts on.
    /// </summary>
    /// <param name="failure">Why it is not.</param>
    /// <returns>This prompter, for chaining.</returns>
    public FakePrompter FailTests(PromptFailure failure)
    {
        TestResult = new PromptTestResult { Failure = failure };
        return this;
    }

    /// <inheritdoc />
    public void Reconfigure(PromptEnvironment environment)
        => Environment = environment ?? throw new ArgumentNullException(nameof(environment));

    /// <inheritdoc />
    public Task<IPromptSession> Create(PromptSetup setup, PromptSessionOptions? options = null, CancellationToken cancellation = default)
    {
        FakePromptSession session = Make(setup, options, cancellation);
        session.Branched = Keep;

        lock (gate)
        {
            created.Add(setup);
            sessions.Add(session);
            loaded[session.Id] = Now;
        }

        OnCreate?.Invoke(session);
        return Task.FromResult<IPromptSession>(session);
    }

    /// <inheritdoc />
    /// <remarks>The answer is scripted in <see cref="OnCreate" />, and <see cref="Asked" /> has what was asked.</remarks>
    public async Task<PromptResult> Ask(PromptSetup setup, string prompt, PromptAskOptions? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        using IDisposable pending = asks.Begin();
        FakePromptSession session = Make(setup, options?.Session, cancellation);
        session.IsTemporary = true;

        lock (gate)
        {
            asked.Add(session);
        }

        try
        {
            CheckOpen();
            OnCreate?.Invoke(session);
            using IDisposable? watching = options?.Watcher is { } watcher ? session.Watch(watcher) : null;

            try
            {
                return await session.Ask(prompt, options?.Request, cancellation);
            }
            finally
            {
                await session.Delivered(cancellation);
            }
        }
        finally
        {
            await session.DisposeAsync();
        }
    }

    private FakePromptSession Make(PromptSetup setup, PromptSessionOptions? options, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(setup);
        cancellation.ThrowIfCancellationRequested();
        CheckOpen();
        IProviderDefinition definition = definitions.Create(setup, Environment);
        definition.Check();
        Environment.CheckImages(options?.IsImageGenerationAllowed == true, options?.ImageGeneration);
        CheckAccount(definition);

        if (setup.WorkspacePath is { } given && !Directory.Exists(given))
        {
            throw PromptException.NoWorkspace(given);
        }

        FakePromptSession session = new(definition.KeyWith(definition.Taken), Time, definition.Provider) { Environment = () => Environment, Places = Places, TempFolders = tempFolders, Setup = setup, FromEnvironment = definition.Taken };
        session.UseWorkspace(setup.WorkspacePath is { } path ? Path.GetFullPath(path) : null);
        session.Open(options);
        return session;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PromptSessionInfo>> List(CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();

        lock (gate)
        {
            return Task.FromResult<IReadOnlyList<PromptSessionInfo>>([.. sessions.Select(Describe).OrderByDescending(info => info.LastLoaded)]);
        }
    }

    /// <inheritdoc />
    public async Task<bool> Delete(string id, CancellationToken cancellation = default)
    {
        if (Find(id) is not { } session)
        {
            return false;
        }

        session.Dispose();
        await session.Closed.WaitAsync(cancellation);

        lock (gate)
        {
            loaded.Remove(session.Id);
            return sessions.RemoveAll(kept => kept.Id == session.Id) > 0;
        }
    }

    /// <inheritdoc />
    public async Task Move(string id, string? workspacePath, CancellationToken cancellation = default)
    {
        FakePromptSession session = await Closed(id, cancellation);
        string? workspace = workspacePath is null ? null : Path.GetFullPath(workspacePath);

        if (workspace is not null && !Directory.Exists(workspace))
        {
            throw PromptException.NoWorkspace(workspacePath);
        }

        session.UseWorkspace(workspace);
    }

    /// <inheritdoc />
    public async Task<IPromptSession> Load(string id, PromptSessionOptions? options = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        CheckOpen();
        FakePromptSession session = await Closed(id, cancellation);
        PromptEnvironment environment = Environment;
        IProviderDefinition definition = definitions.Create(session.Setup, environment);
        definition.Check();
        environment.CheckImages(options?.IsImageGenerationAllowed ?? session.Configuration.IsImageGenerationAllowed, options?.ImageGeneration);

        if (definition.Missing(session.FromEnvironment) is { } missing)
        {
            throw new PromptException(missing);
        }

        CheckAccount(definition);

        if (session.HasWorkspace && !Directory.Exists(session.WorkspacePath))
        {
            throw PromptException.NoWorkspace(session.WorkspacePath);
        }

        lock (gate)
        {
            int index = sessions.IndexOf(session);

            if (index < 0)
            {
                throw Find(id) is null ? PromptException.NotStored(id) : PromptException.Open(id);
            }

            FakePromptSession resumed = session.Resume(definition.KeyWith(session.FromEnvironment));
            resumed.Open(options);
            sessions[index] = resumed;
            loaded[session.Id] = Now;
            return sessions[index];
        }
    }

    /// <inheritdoc />
    public async Task<PromptOpened> LoadOrCreate(string? id, PromptSetup setup, PromptSessionOptions? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        cancellation.ThrowIfCancellationRequested();
        CheckOpen();

        if (id is null || Find(id) is null)
        {
            return new PromptOpened { Session = await Create(setup, options, cancellation), IsNew = true };
        }

        PromptEnvironment environment = Environment;
        IProviderDefinition definition = definitions.Create(setup, environment);
        definition.Check();
        FakePromptSession session = await Closed(id, cancellation);
        environment.CheckImages(options?.IsImageGenerationAllowed ?? session.Configuration.IsImageGenerationAllowed, options?.ImageGeneration);
        CheckAccount(definition);
        string? workspace = setup.WorkspaceOtherThan(session.WorkspacePath);

        if (workspace is null && session.HasWorkspace && !Directory.Exists(session.WorkspacePath))
        {
            throw PromptException.NoWorkspace(session.WorkspacePath);
        }

        bool isSwitched = !setup.IsStoredAs(session.Setup) || session.FromEnvironment != definition.Taken;

        lock (gate)
        {
            int index = sessions.IndexOf(session);

            if (index < 0)
            {
                throw PromptException.Open(id);
            }

            FakePromptSession resumed = session.Resume(definition.KeyWith(definition.Taken));

            if (workspace is not null)
            {
                resumed.UseWorkspace(workspace);
            }

            if (isSwitched)
            {
                resumed.Enter(definition, setup, definition.Taken);
            }

            resumed.Open(options);
            sessions[index] = resumed;
            loaded[session.Id] = Now;
            return new PromptOpened { Session = resumed, IsMoved = workspace is not null, IsSwitched = isSwitched };
        }
    }

    /// <inheritdoc />
    public Task<PromptSessionDetails> Read(string id, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        FakePromptSession session = Find(id) ?? throw PromptException.NotStored(id);

        lock (gate)
        {
            return Task.FromResult(new PromptSessionDetails { Info = Describe(session), Setup = session.Setup with { WorkspacePath = session.HasWorkspace ? session.WorkspacePath : null }, Options = session.Stored });
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptSessionInfo>> Prune(TimeSpan unused, Func<PromptSessionInfo, bool>? filter = null, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(unused, TimeSpan.Zero);
        List<PromptSessionInfo> removed = [];

        foreach (PromptSessionInfo info in await List(cancellation))
        {
            if (Now - info.LastUsed < unused || Find(info.Id) is not { IsDisposed: true } session || filter?.Invoke(info) == false)
            {
                continue;
            }

            await session.Closed.WaitAsync(cancellation);

            lock (gate)
            {
                // Another object is there when it was loaded meanwhile.
                if (sessions.Remove(session))
                {
                    loaded.Remove(info.Id);
                    removed.Add(info);
                }
            }
        }

        return removed;
    }

    /// <inheritdoc />
    public Task<PromptModelList> ListModels(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = definitions.Create(setup, Environment);
        definition.CheckAccount();
        CheckAccount(definition);
        return Task.FromResult(new PromptModelList { Models = Models(setup), IsFromTool = IsModelsFromTool });
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PromptImageModel>> ListModels(PromptImageSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        cancellation.ThrowIfCancellationRequested();
        return setup is CustomImageSetup ? throw new PromptException(PromptFailureKind.Unsupported, "An image generator of the application's own lists no models.") : Task.FromResult(ImageModels(setup));
    }

    /// <inheritdoc />
    public Task<PromptModelResolution> Resolve(PromptSetup setup, PromptModelTarget? model = null, PromptEffortTarget? effort = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = definitions.Create(setup, Environment);
        definition.Check();
        CheckAccount(definition);
        return Task.FromResult(Resolutions(setup, model ?? PromptCapability.Balanced, effort ?? PromptEffort.High));
    }

    /// <inheritdoc />
    public Task<PromptTestResult> Test(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        cancellation.ThrowIfCancellationRequested();

        lock (gate)
        {
            tests.Add(setup);

            try
            {
                IProviderDefinition definition = definitions.Create(setup, Environment);
                definition.Check();
                return Task.FromResult(Accounts.Missing(definition) is { } missing ? new PromptTestResult { Failure = missing } : testResult);
            }
            catch (PromptException exception)
            {
                return Task.FromResult(new PromptTestResult { Failure = exception.Failure });
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>A tool is installed when <see cref="Tools" /> finds it, and signed in when the setup has a key or <see cref="Accounts" /> has its account.</remarks>
    public async Task<PromptToolStatus> GetStatus(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = definitions.Create(AskingOnly(setup), Environment);
        definition.Check();

        if (Tools.Find(definition.Provider) is not { } path)
        {
            return new PromptToolStatus { IsInstalled = false, Failure = new PromptFailure { Kind = PromptFailureKind.ToolMissing, Message = $"There is no program '{definition.Command}'.", IsRetryable = false } };
        }

        PromptToolStatus status = new() { IsInstalled = true, Path = path, Version = Tools.Version, LowestVersion = Tools.LowestVersion };

        if (Tools.Version is { } version && Tools.LowestVersion is { } lowest && version < lowest)
        {
            status = status with { Failure = new PromptFailure { Kind = PromptFailureKind.ToolMissing, Message = $"The tool is version {version}, and {lowest} or later is needed.", Code = "unsupported_version", IsRetryable = false } };
        }

        if (definition.KeyWith(definition.Taken) is not null)
        {
            return status with { IsSignedIn = true };
        }

        if (definition.Provider == PromptProvider.Local)
        {
            return status;
        }

        PromptAccount? account = await Accounts.Get(setup, cancellation);
        return status with { IsSignedIn = account is not null, Account = account };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PromptWindow>> GetWindows(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = definitions.Create(AskingOnly(setup), Environment);
        definition.Check();
        CheckAccount(definition);
        return Task.FromResult(definition.KeyWith(definition.Taken) is null ? Windows(setup) : []);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        List<FakePromptSession> open;

        lock (gate)
        {
            disposed = true;
            open = [.. sessions, .. asked];
        }

        await Task.WhenAll(open.Select(session => session.DisposeAsync().AsTask()));
        await asks.Ended();
    }

    // As the real one does: a question about the tool needs no model.
    private PromptSetup AskingOnly(PromptSetup setup)
        => setup is LocalSetup { Model: null, Models: null } local ? local with { Model = "none" } : setup;

    // The caller holds the lock.
    private PromptSessionInfo Describe(FakePromptSession session)
        => new() { Id = session.Id, Provider = session.Provider, LastLoaded = loaded[session.Id], LastUsed = session.LastPrompted is { } prompted && prompted > loaded[session.Id] ? prompted : loaded[session.Id], WorkspacePath = session.WorkspacePath, Labels = session.Configuration.Labels, Account = session.Setup.AccountFolder };

    private IPromptPlaces? Places(PromptSetup setup)
    {
        IProviderDefinition definition = definitions.Create(setup, Environment);
        return places.Of(definition, () => Environment.PromptsOn(definition.LocalServer));
    }

    private void CheckOpen()
    {
        if (IsDisposed)
        {
            throw new PromptException(PromptFailureKind.Disposed, "The prompter was closed.");
        }
    }

    private void CheckAccount(IProviderDefinition definition)
    {
        if (Accounts.Missing(definition) is { } missing)
        {
            throw new PromptException(missing);
        }
    }

    // The real library keeps a session open once, and waits for one that is just being closed.
    private async Task<FakePromptSession> Closed(string id, CancellationToken cancellation)
    {
        FakePromptSession session = Find(id) ?? throw PromptException.NotStored(id);

        if (!session.IsDisposed)
        {
            throw PromptException.Open(id);
        }

        await session.Closed.WaitAsync(cancellation);
        return session;
    }

    private FakePromptSession? Find(string id)
    {
        if (!Guid.TryParse(id, out Guid guid))
        {
            return null;
        }

        string known = guid.ToString("N");

        lock (gate)
        {
            return sessions.Find(session => session.Id == known);
        }
    }

    // A branch is a session of its own, which the real library stores and can load.
    private void Keep(FakePromptSession fork)
    {
        lock (gate)
        {
            sessions.Add(fork);
            loaded[fork.Id] = Now;
        }
    }
}
