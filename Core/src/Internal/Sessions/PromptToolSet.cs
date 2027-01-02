namespace Markwardt.LiveAi;

/// <summary>
/// The tools a session offers the AI and the server that offers them. <see cref="Serve" />, <see cref="Finish" /> and disposing are for whoever holds the turn of the session, one at a time; the rest can be used at any time.
/// </summary>
internal interface IPromptToolSet : IAsyncDisposable
{
    /// <summary>
    /// Gets the tools the AI is offered now.
    /// </summary>
    IReadOnlyList<PromptTool> Offered { get; }

    /// <summary>
    /// Gets a value indicating whether the tools offered now let the AI edit images.
    /// </summary>
    bool IsEditingImages { get; }

    /// <summary>
    /// Offers the tools of a prompt. The server is kept while what the AI is shown of them stays the same, and so is each tool while what it was made from does.
    /// </summary>
    /// <param name="offer">What decides the tools.</param>
    /// <param name="cancellation">Cancels the work before a server is started.</param>
    /// <returns>Where the tools are.</returns>
    /// <exception cref="PromptException">Two tools have the same name, or image generation is allowed and cannot be used.</exception>
    Task<ToolEndpoint> Serve(PromptToolOffer offer, CancellationToken cancellation = default);

    /// <summary>
    /// Cancels the calls that run and refuses more until <see cref="Finish" />.
    /// </summary>
    void Interrupt();

    /// <summary>
    /// Ends the calls of the prompt that is over and takes those of the next one.
    /// </summary>
    /// <returns>A task that completes when the calls have ended.</returns>
    Task Finish();
}

/// <inheritdoc />
/// <param name="host">Starts the servers.</param>
/// <param name="library">Builds the library's tools.</param>
/// <param name="tasks">The background tasks of the session.</param>
/// <param name="handlers">What the tools need the session for.</param>
/// <param name="calls">Ties the calls to what the AI's tool reports of them.</param>
/// <param name="started">Is told how many tools a server that was started offers.</param>
/// <param name="generators">Makes the generator for an image setup.</param>
/// <param name="images">Gives the image generation setup of the environment as it is now, or <see langword="null" /> for none, which the session can have one of its own in place of.</param>
/// <param name="starter">Gives the starter that runs the commands of the session elsewhere, or <see langword="null" /> to run them here.</param>
internal sealed class PromptToolSet(IPromptToolHost host, IPromptLibraryTools library, IPromptTasks tasks, PromptToolHandlers handlers, IPromptToolCalls calls, Action<int> started, Func<PromptImageSetup, IPromptImageGenerator> generators, Func<PromptImageSetup?> images, Func<IToolProcessStarter?>? starter = null) : IPromptToolSet
{
    private readonly object gate = new();

    private readonly Dictionary<string, (object? Source, object Made)> made = [];

    private IPromptToolServer? server;

    private PromptTool[] offered = [];

    private PromptSessionSettingsSnapshot? current;

    private bool isEditingImages;

    /// <inheritdoc />
    public IReadOnlyList<PromptTool> Offered
    {
        get
        {
            lock (gate)
            {
                return offered;
            }
        }
    }

    /// <inheritdoc />
    public bool IsEditingImages
    {
        get
        {
            lock (gate)
            {
                return isEditingImages;
            }
        }
    }

    private IPromptToolServer? Server
    {
        get
        {
            lock (gate)
            {
                return server;
            }
        }
    }

    /// <inheritdoc />
    public async Task<ToolEndpoint> Serve(PromptToolOffer offer, CancellationToken cancellation = default)
    {
        PromptTool[] tools = [.. Build(offer).Select(Called)];

        if (tools.GroupBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } clash)
        {
            throw new PromptException($"The AI would be offered two tools named '{clash.Key}'.");
        }

        cancellation.ThrowIfCancellationRequested();
        calls.ShowsImages = ShowsImages(offer);

        lock (gate)
        {
            current = offer.Settings;
        }

        if (Server is not { } serving || !IsSameOffer(tools, Offered))
        {
            await DisposeAsync();
            serving = host.Start(tools, calls);
            started(tools.Length);
        }
        else if (!tools.SequenceEqual(Offered))
        {
            serving.Replace(tools);
        }

        lock (gate)
        {
            server = serving;
            offered = tools;
        }

        return serving.Endpoint with
        {
            HasShell = offer.Settings.IsShellAllowed,
            IsReadOnly = !offer.Settings.IsWorkspaceWriteAllowed,
            SessionName = library.SessionName,
            TempName = library.TempName,
            DownloadName = offer.Settings.IsWebAllowed ? library.DownloadName : string.Empty,
            FileLimit = offer.Settings.Storage.FileLimit,
            Retention = offer.Settings.Storage.Retention
        };
    }

    /// <inheritdoc />
    public void Interrupt()
        => Server?.Interrupt();

    /// <inheritdoc />
    public Task Finish()
        => Server?.Finish() ?? Task.CompletedTask;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        IPromptToolServer? stopped;

        lock (gate)
        {
            stopped = server;
            server = null;
            offered = [];
        }

        if (stopped is not null)
        {
            await stopped.DisposeAsync();
        }
    }

    private IEnumerable<PromptTool> Build(PromptToolOffer offer)
    {
        (PromptSessionSettingsSnapshot settings, PromptFileView view, IPromptEngine engine) = (offer.Settings, offer.View, offer.Engine);
        List<PromptTool> tools = [.. Keep("files", view, () => library.Create(view.Files))];

        if (settings.IsShellAllowed)
        {
            tools.Add(Keep("shell", view.Folder, () => library.CreateShell(view.Folder, tasks)));
        }

        if (ShowsImages(offer))
        {
            tools.Add(Keep("image", view, () => library.CreateImage(view.Files)));
        }

        if (settings.IsWebAllowed)
        {
            // The web tools run here, so an AI kept to its workspace, by its sandbox or by where its commands run, gets ones that cannot reach this computer or its network.
            bool isConfined = (!settings.IsShellAllowed && !settings.IsSystemAccessAllowed) || starter?.Invoke()?.Confines(view.Folder) == true;
            tools.Add(Keep("fetch", isConfined, () => isConfined ? library.CreatePublicFetch() : library.CreateFetch()));
            tools.Add(Keep("download", (view, isConfined), () => isConfined ? library.CreatePublicDownload(view.Files, handlers.FileLimit) : library.CreateDownload(view.Files, handlers.FileLimit)));

            if (settings.Search is not null || !engine.NativeSearch)
            {
                tools.Add(Keep("search", settings.Search, () => library.CreateSearch(settings.Search)));
            }
        }

        bool isEditing = false;

        if (settings.IsImageGenerationAllowed && (settings.ImageGeneration ?? images()) is { } setup)
        {
            IPromptImageGenerator generator = Keep("generator", setup, () => Generator(setup, settings.ImageGeneration is null ? "environment" : "session"));
            isEditing = settings.IsImageEditingAllowed && generator.Features.HasFlag(PromptImageFeatures.Editing);
            tools.Add(Keep("generate", (view, generator, isEditing), () => library.CreateGenerateImage(view.Files, generator, isEditing)));
        }

        lock (gate)
        {
            isEditingImages = isEditing;
        }

        tools.Add(Keep("time", null, library.CreateTime));
        tools.Add(Keep("tools", null, () => library.CreateToolSearch(() => Offered)));

        bool isChoiceRequired = settings.Delegation == PromptDelegation.ChoicesOnly;
        bool isDelegating = !offer.IsHelper && settings.Delegation != PromptDelegation.Off && !(isChoiceRequired && settings.Helpers.Count == 0);

        if (isDelegating)
        {
            // Made again only when what the AI is shown of it changes.
            string shown = $"{isChoiceRequired}{string.Concat(settings.Helpers.Select(helper => $"\0{helper.Name}\0{helper.Description}"))}";
            tools.Add(Keep("delegate", shown, () => library.CreateDelegate(Delegate, tasks, settings.Helpers, isChoiceRequired)));
        }

        if (settings.IsShellAllowed || isDelegating)
        {
            tools.AddRange(Keep("tasks", null, () => library.CreateTasks(tasks)));
        }

        tools.AddRange(settings.Tools);

        if (settings.Asker is not null)
        {
            tools.Add(Keep("ask", null, () => library.CreateAsk(handlers.Ask)));
        }

        return [.. tools, handlers.Respond];
    }

    private bool ShowsImages(PromptToolOffer offer)
        => offer.Model?.AcceptsImages != false && offer.Engine.Accepts("image/png");

    // What waits for other work can tell by it which call of which prompt waits.
    private PromptTool Called(PromptTool tool)
        => Keep($"call {tool.Name}", tool, () => tool with { Handler = (call, cancellation) => ToolCallScope.Run(handlers.Place(), () => tool.Handler(call, cancellation), call.CallId, cancellation) });

    private TMade Keep<TMade>(string name, object? source, Func<TMade> make)
        where TMade : notnull
    {
        if (made.TryGetValue(name, out (object? Source, object Made) kept) && Equals(kept.Source, source))
        {
            return (TMade)kept.Made;
        }

        TMade fresh = make();
        made[name] = (source, fresh);
        return fresh;
    }

    private IPromptImageGenerator Generator(PromptImageSetup setup, string source)
    {
        try
        {
            setup.Validate();
        }
        catch (PromptException exception)
        {
            throw new PromptException(exception.Failure with { Message = $"The session allows image generation, but the image generation of the {source} cannot be used: {exception.Message}" }, null, exception);
        }

        return generators(setup);
    }

    // What the AI is shown decides whether its tool has to be told anew; what runs behind it does not.
    private bool IsSameOffer(IReadOnlyList<PromptTool> tools, IReadOnlyList<PromptTool> others)
        => tools.Count == others.Count && tools.Zip(others).All(pair => pair.First.Name == pair.Second.Name && pair.First.Description == pair.Second.Description && JsonElement.DeepEquals(pair.First.InputSchema, pair.Second.InputSchema));

    private async Task<string> Delegate(string task, bool shareContext, string? name, CancellationToken cancellation = default)
        => await handlers.Delegate(task, shareContext, Chosen(name), cancellation);

    private PromptHelper? Chosen(string? name)
    {
        PromptSessionSettingsSnapshot? settings;

        lock (gate)
        {
            settings = current;
        }

        // One the application took away while the prompt runs is not used any more, though the AI was shown it.
        IReadOnlyList<PromptHelper> shown = settings?.Helpers ?? [];
        IReadOnlyList<PromptHelper> helpers = handlers.Helpers?.Invoke() is { } now ? [.. shown.Where(helper => now.Any(other => string.Equals(other.Name, helper.Name, StringComparison.OrdinalIgnoreCase)))] : shown;
        string names = string.Join(", ", helpers.Select(helper => helper.Name));

        if (settings is null || settings.Delegation == PromptDelegation.Off)
        {
            throw new InvalidOperationException("Handing tasks to helpers is switched off.");
        }

        if (name is null)
        {
            return settings.Delegation == PromptDelegation.ChoicesOnly ? throw new InvalidOperationException($"Name a helper: {names}.") : null;
        }

        return helpers.FirstOrDefault(helper => string.Equals(helper.Name, name, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException(helpers.Count == 0 ? "There is no helper to choose by name." : $"There is no helper named '{name}'. The helpers are: {names}.");
    }
}
