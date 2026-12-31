namespace Markwardt.LiveAi;

/// <inheritdoc />
internal sealed class PromptSession : IPromptSession, IPromptCollector, IPromptExecutor
{
    private string? apiKey;

    private readonly IPromptSessionStore store;

    private IPromptToolService service;

    private volatile IPromptEngine engine;

    private readonly IPromptChain chain = new PromptChain();

    private readonly IPromptHandover handover = new PromptHandover();

    private readonly string historyName = "history.md";

    private bool historyDue;

    private readonly ITurnRunner runner;

    private readonly IPromptToolHost toolHost;

    private readonly IPromptLibraryTools libraryTools;

    private readonly IPromptSessionOpener opener;

    private readonly Func<IToolProcessStarter?>? starter;

    private readonly PromptSessionSettings settings;

    private readonly SemaphoreSlim turn = new(1, 1);

    private readonly object gate = new();

    private readonly CancellationTokenSource closing = new();

    private readonly List<string> notes = [];

    private int notesInFlight;

    private readonly Broadcast<PromptEvent> output = new();

    private readonly List<Queued> queued = [];

    private readonly Dictionary<string, Pending> pending = [];

    private readonly string respondName = "respond";

    private readonly IPromptSchema schemas = new PromptSchema();

    private readonly int corrections = 2;

    private readonly string delegatedNote = "A task was delegated to you by another AI that is working with the user and cannot see your work. Do it, and answer with the result only: what you found or did, in a form the other AI can use as it is.";

    private readonly string sharedNote = "A task was delegated to you by another AI that is working with the user, and you continue its conversation as it stood before its current request. Do the task, and answer with the result only: what you found or did, in a form the other AI can use as it is.";

    private readonly string imageNote = "This message was sent by the view_image tool you called to look at an image, not typed by the user.";

    private readonly string followUpText = "This message was sent because a background task of yours ended without you hearing of it. The user did not type it.";

    private bool tasksClosing;

    private PromptSessionState state = PromptSessionState.Waiting;

    private Task pumping = Task.CompletedTask;

    private PromptTool? respondTool;

    private PromptTool? askTool;

    private PromptTool? imageTool;

    private PromptTool? fetchTool;

    private PromptTool? downloadTool;

    private bool webConfined;

    private PromptTool? searchTool;

    private IPromptSearch? searchWith;

    private PromptTool? generateTool;

    private PromptImageSetup? generateWith;

    private readonly Func<PromptImageSetup, IPromptImageGenerator> generators;

    private readonly Func<PromptImageSetup?> imageSetups;

    private IPromptImageGenerator? imageGenerator;

    private PromptTool? timeTool;

    private PromptTool? toolSearchTool;

    private PromptTool? delegateTool;

    private string? delegateShape;

    private IReadOnlyList<PromptHelper> turnHelpers = [];

    private PromptDelegation turnDelegation;

    private readonly SemaphoreSlim delegating = new(3, 3);

    private bool isHelper;

    private string? turnText;

    private ReadGrants grants = new();

    private DateTimeOffset? turnStarted;

    private PromptSessionRecord current;

    private PromptSessionRecord? spawnedFrom;

    private string? spawnedSchema;

    private ToolEndpoint? spawnedTools;

    private IReadOnlyDictionary<string, string> descriptors;

    private DiskStore workspaceStore;

    private IStoragePool pool;

    private IStore sessionStore;

    private IStore cacheStore;

    private IWorkspaceTemp? workspaceTemp;

    private bool ownsPool = true;

    private PromptTool[]? fileTools;

    private PromptTool? shellTool;

    private PromptTool[]? taskTools;

    private readonly IPromptTasks tasks;

    private string? shellFolder;

    private DiskStore? fileToolWorkspace;

    private IPromptToolServer? toolServer;

    private PromptTool[] servedTools = [];

    private volatile IPromptProcess? live;

    private volatile IPromptProcess? active;

    private Task teardown = Task.CompletedTask;

    private bool teardownScheduled;

    private Task saving = Task.CompletedTask;

    private bool saveRequested;

    private bool saveRunning;

    private PromptUsage usage = new();

    private CancellationTokenSource? turnInterrupt;

    private bool turnInterrupted;

    private TaskCompletionSource turnEnded = new();

    private bool turnForced;

    private readonly TimeSpan interruptDeadline = TimeSpan.FromSeconds(10);

    private readonly TimeSpan stopGrace = TimeSpan.FromSeconds(2);

    private readonly TimeSpan retryLimit = TimeSpan.FromMinutes(10);

    private PromptFailure? turnFailure;

    private bool instructionsKnown;

    private string? knownInstructions;

    private readonly List<Queued> delivered = [];

    private readonly List<Unread> unread = [];

    private readonly IPromptRequester requester;

    private readonly IPromptLog log;

    private IPromptProcess? workProcess;

    private bool disposed;

    private Task? disposal;

    private PromptSessionRecord persisted;

    private readonly TimeSpan selectionLifetime = TimeSpan.FromHours(1);

    private (PromptModelRequest Request, DateTimeOffset Time)? selected;

    private IReadOnlyList<string> said = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptSession" /> class.
    /// </summary>
    /// <param name="record">What is stored about the session.</param>
    /// <param name="apiKey">The API key to run with, or <see langword="null" /> to use the configured subscription.</param>
    /// <param name="store">Keeps the record.</param>
    /// <param name="service">The tool service that made the session.</param>
    /// <param name="engine">Runs the prompts.</param>
    /// <param name="runner">Runs the engine's process.</param>
    /// <param name="toolHost">Starts the servers that offer the caller's tools.</param>
    /// <param name="libraryTools">Builds the library's file tools.</param>
    /// <param name="opener">Opens the sessions that branches are made into.</param>
    /// <param name="logger">The caller's logger, or <see langword="null" /> for none.</param>
    /// <param name="time">The clock the timeouts, retries and schedules of the session run on, or <see langword="null" /> for the system's.</param>
    /// <param name="generators">Makes the generator for an image setup, or <see langword="null" /> to make it by the type of the setup.</param>
    /// <param name="images">Gives the image generation setup of the environment as it is when a prompt starts, or <see langword="null" /> for an environment without one.</param>
    /// <param name="starter">Gives the starter of the environment that runs the shell commands of the session, or <see langword="null" /> to run them here.</param>
    public PromptSession(PromptSessionRecord record, string? apiKey, IPromptSessionStore store, IPromptToolService service, IPromptEngine engine, ITurnRunner runner, IPromptToolHost toolHost, IPromptLibraryTools libraryTools, IPromptSessionOpener opener, ILogger? logger = null, TimeProvider? time = null, Func<PromptImageSetup, IPromptImageGenerator>? generators = null, Func<PromptImageSetup?>? images = null, Func<IToolProcessStarter?>? starter = null)
    {
        this.generators = generators ?? (options => options.CreateGenerator());
        imageSetups = images ?? (() => null);
        // Whatever still ran when the session was last closed can no longer be followed.
        current = record with { Tasks = [.. record.Tasks.Select(task => task.State == PromptStoredTaskState.Running ? task with { State = PromptStoredTaskState.Lost } : task)] };
        persisted = record;
        log = new PromptLog(logger);
        Time = time ?? TimeProvider.System;
        tasks = new PromptTasks(Time, BeginCommand, starter, record.Tasks.Select(task => int.TryParse(task.Id.AsSpan(task.Id.IndexOf('-') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0).DefaultIfEmpty().Max());
        tasks.Started += OnTaskStarted;
        tasks.Ended += OnTaskEnded;
        this.starter = starter;
        this.apiKey = apiKey;
        this.store = store;
        this.service = service;
        this.engine = engine;
        this.runner = runner;
        this.toolHost = toolHost;
        this.libraryTools = libraryTools;
        this.opener = opener;
        requester = new PromptRequester(this);
        settings = new PromptSessionSettings(record, [.. libraryTools.GetReservedNames(), respondName]);
        settings.Changed += OnSettingsChanged;
        workspaceStore = new DiskStore(Path.GetFullPath(record.WorkingFolder), !record.IsSystemAccessAllowed);
        descriptors = Describe(record);
        pool = new StoragePool(Time, record.Storage, store.GetStorageFolder(record.Id), message => log.StorageProblem(Id, message));
        historyDue = record.Earlier.Count > 0;
        sessionStore = pool.Create("session", false);
        cacheStore = pool.Create("cache", true);
        Workspace = new CurrentStore(() => Files);
    }

    /// <inheritdoc />
    public TimeProvider Time { get; }

    /// <inheritdoc />
    public string WorkspacePath
    {
        get
        {
            lock (gate)
            {
                return current.WorkingFolder;
            }
        }
    }

    /// <inheritdoc />
    public IStore Workspace { get; }

    /// <summary>
    /// Gets the store the AI's file tools work on: the workspace, if there is one, with the session storage and the cache at their places in the top level.
    /// </summary>
    internal IStore Files
    {
        get
        {
            lock (gate)
            {
                SyncWorkspace(!settings.IsSystemAccessAllowed);
                return new MountedStore(new GrantedStore(new WorkspaceTempStore(workspaceStore, WorkspaceTempOf()), new DiskStore(workspaceStore.Folder, false), grants), new Dictionary<string, IStore> { [libraryTools.SessionName] = sessionStore, [libraryTools.CacheName] = cacheStore });
            }
        }
    }

    /// <inheritdoc />
    public string Id => current.Id.ToString("N");

    /// <inheritdoc />
    public PromptProvider Provider => engine.Provider;

    /// <inheritdoc />

    /// <inheritdoc />
    public PromptUsage Usage
    {
        get
        {
            lock (gate)
            {
                return usage;
            }
        }
    }

    /// <inheritdoc />
    public IPromptSessionConfiguration Configuration => settings;

    /// <inheritdoc />
    public IPromptSessionTransientConfiguration Transient => settings;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Descriptors
    {
        get
        {
            lock (gate)
            {
                return descriptors;
            }
        }
    }

    /// <summary>
    /// Gets the settings, with the tools, the external servers and the asker.
    /// </summary>
    internal PromptSessionSettings Settings => settings;

    /// <inheritdoc />
    public PromptSessionState State
    {
        get
        {
            lock (gate)
            {
                return state;
            }
        }
    }

    private bool Stale
    {
        get
        {
            PromptSessionSettingsSnapshot snapshot = settings.Snapshot();

            lock (gate)
            {
                return spawnedFrom is { } started && !started.SameProcess(Merge(current, snapshot));
            }
        }
    }

    private bool Disposed
    {
        get
        {
            lock (gate)
            {
                return disposed;
            }
        }
    }

    private bool TurnForced
    {
        get
        {
            lock (gate)
            {
                return turnForced;
            }
        }
    }

    private bool TurnInterrupted
    {
        get
        {
            lock (gate)
            {
                return turnInterrupted;
            }
        }
    }

    /// <inheritdoc />
    public IDisposable Subscribe(IObserver<PromptEvent> observer)
        => output.Subscribe(observer);

    /// <inheritdoc />
    public async Task<string> Request(object input, PromptRequestOptions? options = null, CancellationToken cancellation = default)
        => (await Collect(input, options, cancellation)).Text;

    /// <inheritdoc />
    public Task<PromptResult> Collect(object input, PromptRequestOptions? options = null, CancellationToken cancellation = default)
    {
        return requester.Collect(input, options ?? new(), cancellation);
    }

    /// <inheritdoc />
    public IAsyncEnumerable<PromptEvent> Execute(PromptRun run, CancellationToken cancellation = default)
    {

        return run.Mode switch
        {
            PromptRequestMode.Direct => Direct(run, cancellation),
            PromptRequestMode.Mixed => Mixed(run, cancellation),
            PromptRequestMode.Fork => Forked(run, cancellation),
            _ => throw new ArgumentOutOfRangeException(nameof(run))
        };
    }

    /// <inheritdoc />
    public async Task Send(object input, PromptSendOptions? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        foreach (string note in options?.Notes ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(note);
        }

        string text = input is string literal ? literal : PromptJson.Serialize(input);
        IReadOnlyList<PromptAttachment> files = options?.Attachments ?? [];

        if (files.Count > 0)
        {
            _ = files.Prepare(text, engine);
        }

        await Deliver(new Queued(text, files, null, options?.Notes ?? []), false, cancellation);
    }

    /// <summary>
    /// Runs one turn of the main conversation with the engine and reports its events, once the conversation is free.
    /// </summary>
    /// <param name="run">What the AI is given.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The events of the turn.</returns>
    private async IAsyncEnumerable<PromptEvent> Turn(PromptRun run, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        CheckSchema(run.Schema);

        (string prompt, IReadOnlyList<PromptAttachment> binary) = run.Attachments.Count == 0 ? (run.Text, run.Attachments) : run.Attachments.Prepare(run.Text, engine);
        ObjectDisposedException.ThrowIf(Disposed, this);

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token);
        using CancellationTokenSource interruption = new();

        lock (gate)
        {
            Interruptible(interruption);
            turnText = prompt;
            turnStarted = Time.GetUtcNow();
        }

        bool succeeded = false;

        try
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            using CancellationTokenSource running = CancellationTokenSource.CreateLinkedTokenSource(linked.Token, interruption.Token);
            using IPromptRetryBudget budget = Budget(interruption);
            TurnStart? start = await Begin(run, running.Token, linked.Token);
            bool interrupted = start is null;

            if (start is not null)
            {
                bool delivered = false;
                // The tool is asked in the prompt for a schema it would refuse.
                bool isPrompted = run.Schema is not null && start.Schema is null;
                string asked = isPrompted ? $"{prompt}\n\n{Asked(run.Schema!.Value)}" : prompt;
                asked = start.Handover is null ? asked : $"{start.Handover}\n\n{asked}";
                bool handing = start.Handover is not null;
                IReadOnlyList<PromptAttachment> attached = binary;

                for (int attempt = 0; ; attempt++)
                {
                    // Of an answer that has to follow a schema, the last thing said is held back until it is checked.
                    string? answer = null;
                    string? held = null;

                    await using (IAsyncEnumerator<PromptEngineEvent> events = Run(start, asked, attached, running.Token).GetAsyncEnumerator(running.Token))
                    {
                        while (true)
                        {
                            try
                            {
                                if (!await events.MoveNextAsync())
                                {
                                    break;
                                }
                            }
                            catch (Exception exception) when (IsInterruption(exception, interruption, linked.Token))
                            {
                                interrupted = true;
                                break;
                            }

                            PromptEngineEvent output = events.Current;

                            if (output.Kind == PromptEngineEventKind.Read)
                            {
                                lock (gate)
                                {
                                    unread.RemoveAll(entry => entry.Id == output.Text);
                                }
                            }

                            if (!delivered && output.Kind is not (PromptEngineEventKind.Failed or PromptEngineEventKind.Read) && output.Event is not (PromptWindowsEvent or PromptRetryEvent or PromptModelChangedEvent))
                            {
                                delivered = true;
                                Delivered(start);
                            }

                            // The handover has arrived when the AI shows that it works on the prompt it was in.
                            if (handing && (output.Kind == PromptEngineEventKind.Reply || output.Event is PromptDeltaEvent or PromptThinkingEvent or PromptToolCallEvent))
                            {
                                handing = false;
                                await Received(start.Record.Handover!, linked.Token);
                            }

                            if (output.Kind == PromptEngineEventKind.Failed && TurnInterrupted)
                            {
                                continue;
                            }

                            if (held is not null && (output.Kind is PromptEngineEventKind.Reply or PromptEngineEventKind.Failed || output.Event is PromptToolCallEvent or PromptToolResultEvent))
                            {
                                yield return new PromptMessageEvent { Text = held };
                                held = null;
                            }

                            if (output.Kind == PromptEngineEventKind.Failed)
                            {
                                throw new PromptSessionException(output.Cause);
                            }

                            Watch(output, budget, interruption);

                            if (output.Kind == PromptEngineEventKind.Session && output.Text != current.AiSessionId)
                            {
                                Update(snapshot => snapshot with { AiSessionId = output.Text, ForkedFrom = null, ForkedAt = null });
                                await Persist(linked.Token);
                            }
                            else if (output.Kind == PromptEngineEventKind.Reply)
                            {
                                if (run.Schema is null)
                                {
                                    yield return new PromptMessageEvent { Text = output.Text };
                                }
                                else
                                {
                                    answer = held = isPrompted ? schemas.Bare(output.Text) : output.Text;
                                }
                            }
                            else if (output.Kind == PromptEngineEventKind.Event)
                            {
                                if (output.Event is PromptUsageEvent used)
                                {
                                    lock (gate)
                                    {
                                        usage = usage.Plus(used.Usage);
                                    }
                                }

                                yield return output.Event is PromptToolCallEvent call ? call.Unified() : output.Event!;
                            }
                        }
                    }

                    if (run.Schema is not { } wanted || interrupted || TurnInterrupted || GivenUp is not null)
                    {
                        if (held is not null)
                        {
                            yield return new PromptMessageEvent { Text = held };
                        }

                        break;
                    }

                    (string read, string? problem) = schemas.Read(wanted, answer);

                    if (problem is null)
                    {
                        if (held is not null || read != answer)
                        {
                            yield return new PromptMessageEvent { Text = read };
                        }

                        break;
                    }

                    if (held is not null)
                    {
                        yield return new PromptMessageEvent { Text = held };
                    }

                    if (attempt == corrections)
                    {
                        throw new PromptSessionOutputException(answer is null ? "The AI wrote no structured output." : $"The AI's structured output does not follow the schema:\n{problem}", answer);
                    }

                    asked = isPrompted ? $"{Correction(problem)}\n\n{Asked(wanted)}" : Correction(problem);
                    attached = [];

                    lock (gate)
                    {
                        // The conversation has begun by now, so a process that has to be started again resumes it.
                        start = start with { Record = current, Notes = delivered ? [] : start.Notes, Told = delivered ? 0 : start.Told };
                    }
                }
            }

            if (GivenUp is { } failure)
            {
                throw new PromptSessionException(failure);
            }

            if (interrupted || TurnInterrupted)
            {
                yield return new PromptInterruptedEvent();
            }
            else
            {
                succeeded = true;

                if (start?.Handover is not null)
                {
                    await Received(start.Record.Handover!, linked.Token);
                }
            }
        }
        finally
        {
            lock (gate)
            {
                Uninterruptible();
                turnStarted = null;
                notesInFlight = 0;
                Requeue(!succeeded);
            }

            if (toolServer is { } serving)
            {
                await serving.Finish();
            }

            turn.Release();
        }
    }

    /// <summary>
    /// Makes input that was added to the work and that the tool never recorded wait again, ahead of what came after it. The caller holds the lock.
    /// </summary>
    /// <param name="abandoned">Whether the work was interrupted or failed, in which case what a tool of the AI gave is dropped, as nothing waits for it any more.</param>
    private void Requeue(bool abandoned)
    {
        List<Queued> again = [];

        foreach (Unread entry in unread.Where(entry => !(abandoned && entry.FromTool)))
        {
            delivered.RemoveAll(entry.Items.Contains);
            notes.AddRange(entry.Told);
            again.AddRange(entry.Items.Where(item => item.Request is null || pending.ContainsKey(item.Request)));
        }

        unread.Clear();

        if (!disposed)
        {
            queued.InsertRange(0, again);
        }
    }

    /// <inheritdoc />
    public async Task<bool> Interrupt(CancellationToken cancellation = default)
    {
        CancellationTokenSource? source;
        IPromptProcess? process;
        Task ended;
        bool first;

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            source = turnInterrupt;

            if (source is null)
            {
                return false;
            }

            first = !turnInterrupted;
            turnInterrupted = true;
            process = active;
            ended = turnEnded.Task;
        }

        IReadOnlyList<(string Id, string Description)> stopped = tasks.StopAll();
        tasks.Mute();
        Remember(stopped);
        return await Halt(source, process, ended, first, cancellation);
    }

    private PromptFailure? GivenUp
    {
        get
        {
            lock (gate)
            {
                return turnFailure;
            }
        }
    }

    private IPromptRetryBudget Budget(CancellationTokenSource source)
        => new PromptRetryBudget(Time, retryLimit, engine.TimesRetriesFromLatest, failure => GiveUp(source, failure));

    // What a tool reports while it works says whether it is retrying, and whether that is worth waiting for.
    private void Watch(PromptEngineEvent happened, IPromptRetryBudget budget, CancellationTokenSource source)
    {
        if (happened.Event is PromptRetryEvent retry)
        {
            if (retry.Failure.Kind.EndsRetrying)
            {
                GiveUp(source, retry.Failure);
            }
            else
            {
                budget.Retried(retry.Failure);
            }
        }
        else if (happened.Kind == PromptEngineEventKind.Reply || happened.Event is PromptDeltaEvent or PromptThinkingEvent or PromptToolCallEvent or PromptToolResultEvent or PromptNoticeEvent)
        {
            budget.Progressed();
        }
    }

    /// <summary>
    /// Ends work that failed although its tool would go on, as an interrupt does, so that the conversation is kept.
    /// </summary>
    /// <param name="source">The interruption of the work.</param>
    /// <param name="failure">What the work failed with.</param>
    private void GiveUp(CancellationTokenSource source, PromptFailure failure)
    {
        IPromptProcess? process;
        Task ended;

        lock (gate)
        {
            if (turnInterrupt != source || turnInterrupted)
            {
                return;
            }

            turnFailure = failure;
            turnInterrupted = true;
            process = active;
            ended = turnEnded.Task;
            current = current with { EndedBecause = failure.Message };
        }

        RequestSave();

        _ = Halt(source, process, ended, true).ContinueWith(static task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    private async Task<bool> Halt(CancellationTokenSource source, IPromptProcess? process, Task ended, bool first, CancellationToken cancellation = default)
    {
        try
        {
            // A process that was not given the work yet cannot be asked to stop it.
            if (process is { IsRunning: true })
            {
                if (first)
                {
                    _ = Enforce(source, process, ended);
                }

                using CancellationTokenSource asking = CancellationTokenSource.CreateLinkedTokenSource(cancellation, source.Token);

                if (!await process.Interrupt(asking.Token))
                {
                    await source.CancelAsync();
                }
            }
            else
            {
                await source.CancelAsync();
            }
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (Exception exception) when (exception is OperationCanceledException or PromptSessionException or IOException && !cancellation.IsCancellationRequested && (ended.IsCompleted || TurnForced))
        {
            // The request was given up with the process it was written to.
        }
        finally
        {
            // After the tool was told, so that it does not go on to its next step on seeing a call fail. Not when the turn ended meanwhile, as the calls of the next one are not to be refused.
            lock (gate)
            {
                if (turnInterrupt == source)
                {
                    toolServer?.Interrupt();
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Ends work that was interrupted and has not stopped within the deadline. The process is ended first, so that what it wrote, such as the tokens used, is still read, and the work is cancelled if that does not end it.
    /// </summary>
    /// <param name="source">The interruption of the work.</param>
    /// <param name="process">The process that was asked to stop.</param>
    /// <param name="ended">Completes when the work has ended.</param>
    /// <returns>A task that completes when the work has ended or was cancelled.</returns>
    private async Task Enforce(CancellationTokenSource source, IPromptProcess process, Task ended)
    {
        if (await EndsWithin(ended, interruptDeadline))
        {
            return;
        }

        lock (gate)
        {
            if (turnInterrupt != source)
            {
                return;
            }

            turnForced = true;
            process.Stop();
        }

        if (await EndsWithin(ended, stopGrace))
        {
            return;
        }

        lock (gate)
        {
            if (turnInterrupt == source)
            {
                _ = source.CancelAsync();
            }
        }
    }

    private async Task<bool> EndsWithin(Task ended, TimeSpan limit)
    {
        using CancellationTokenSource timer = new();
        await Task.WhenAny(ended, Task.Delay(limit, Time, timer.Token));
        await timer.CancelAsync();
        return ended.IsCompleted;
    }

    // The caller holds the lock.
    private void Interruptible(CancellationTokenSource interruption)
    {
        turnInterrupt = interruption;
        turnInterrupted = false;
        turnForced = false;
        turnFailure = null;
        turnEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // The caller holds the lock.
    private void Uninterruptible()
    {
        turnInterrupt = null;
        turnForced = false;
        turnEnded.TrySetResult();
    }

    // Whether work ended with an exception because it was interrupted: it was cancelled for that, or its process was ended for not stopping by itself.
    private bool IsInterruption(Exception exception, CancellationTokenSource interruption, CancellationToken cancellation)
        => !cancellation.IsCancellationRequested && (exception is OperationCanceledException ? interruption.IsCancellationRequested || TurnForced : exception is PromptSessionException or IOException && TurnForced);

    /// <inheritdoc />
    public IDisposable GrantReadAccess(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ObjectDisposedException.ThrowIf(Disposed, this);

        string full = Path.GetFullPath(folder);
        return Directory.Exists(full) ? grants.Add(new DiskStore(full, false).Resolve(string.Empty)) : throw new DirectoryNotFoundException($"The folder '{folder}' does not exist.");
    }

    /// <inheritdoc />
    public Task<IPromptSession> Fork(PromptHistoryPoint? at = null, CancellationToken cancellation = default)
        => Branch(at, cancellation);

    /// <inheritdoc />
    public Task<IPromptSession> ForkFinished(CancellationToken cancellation = default)
    {
        DateTimeOffset before;

        lock (gate)
        {
            before = turnStarted ?? Time.GetUtcNow();
        }

        return Branch(null, cancellation, false, (source, token) => engine.BranchFinished(source, before, token));
    }

    /// <inheritdoc />
    public async Task Rewind(PromptHistoryPoint to, CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token);

        try
        {
            ObjectDisposedException.ThrowIf(Disposed, this);

            PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
            PromptSessionRecord source;

            lock (gate)
            {
                source = Merge(current, snapshot);
            }

            IReadOnlyList<PromptSegment> segments = source.ToLink().Segments;
            PromptSegment segment = to.Part >= 0 && to.Part < segments.Count ? segments[to.Part] : throw new PromptSessionException("The session has no conversation at that entry.");

            if (segment.Conversation is null)
            {
                throw new PromptSessionException("The session has no conversation to rewind.");
            }

            (IPromptEngine earlier, IPromptToolService owner, string? key) = EngineOf(segment);
            bool moving = earlier.Provider != engine.Provider;
            PromptSessionRecord target = On(source, earlier, segment) with
            {
                Earlier = [.. segments.Take(to.Part)],
                Retired = [.. source.Retired, .. segments.Skip(to.Part).Where(dropped => dropped.AiSessionId is not null)]
            };
            PromptBranch branch = await earlier.Branch(Guarded(target.ToStart(key, null, null)), to with { Part = 0 }, linked.Token);
            target = target with { AiSessionId = branch.AiSessionId, ForkedFrom = branch.ForkedFrom, ForkedAt = branch.ForkedAt };
            await store.Save(target.ToLink(), linked.Token);

            if (moving || to.Part < segments.Count - 1)
            {
                await Release(true);
                Adopt(target, owner, key);

                if (moving)
                {
                    Generalize(snapshot, settings);
                }
            }
            else
            {
                lock (gate)
                {
                    persisted = target;
                    current = target with { Tasks = current.Tasks, EndedBecause = current.EndedBecause };
                }
            }

            lock (gate)
            {
                historyDue = source.IsMoved;
            }

            await WriteHistory(linked.Token);

            await Release(true);
            log.Moved(Id, "rewound");
        }
        finally
        {
            turn.Release();
        }
    }

    /// <inheritdoc />
    public async Task Move(string? workspacePath, CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);

        string? workspace = workspacePath is null ? null : Path.GetFullPath(workspacePath);

        if (workspace is not null && !Directory.Exists(workspace))
        {
            throw new DirectoryNotFoundException($"The workspace folder '{workspacePath}' does not exist.");
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token);

        try
        {
            ObjectDisposedException.ThrowIf(Disposed, this);

            string folder = workspace ?? store.GetWorkspaceFolder(current.Id);
            bool made = !Directory.Exists(folder);
            Directory.CreateDirectory(folder);

            PromptSessionRecord source;

            lock (gate)
            {
                source = current;
            }

            try
            {
                IReadOnlyList<PromptSegment> segments = source.ToLink().Segments;

                foreach (PromptSegment segment in segments.Where(segment => segment.Conversation is not null).DistinctBy(segment => (segment.Provider, segment.Conversation)))
                {
                    IPromptEngine held = EngineOf(segment).Engine;

                    // An earlier conversation that the tool has lost must not keep the session from being moved.
                    if (segment == segments[^1] || held.HasSession(segment.Conversation!))
                    {
                        await held.MoveSession(segment.Conversation!, folder, linked.Token);
                    }
                }

                Update(record => record with { WorkingFolder = folder, WorkspacePath = workspace });

                lock (gate)
                {
                    workspaceStore = new DiskStore(folder, !settings.IsSystemAccessAllowed);
                }

                await Persist(linked.Token);
            }
            catch
            {
                Update(record => record with { WorkingFolder = source.WorkingFolder, WorkspacePath = source.WorkspacePath });

                lock (gate)
                {
                    workspaceStore = new DiskStore(source.WorkingFolder, !settings.IsSystemAccessAllowed);
                }

                if (made)
                {
                    Directory.Delete(folder, true);
                }

                throw;
            }

            await Release(true);
            log.Moved(Id, "moved to another workspace");

            if (source.WorkspacePath is null && workspace is not null && source.WorkingFolder != folder && Directory.Exists(source.WorkingFolder))
            {
                try
                {
                    Directory.Delete(source.WorkingFolder, true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        finally
        {
            turn.Release();
        }
    }

    /// <inheritdoc />
    public Task Compact(CancellationToken cancellation = default)
        => Operate(async (process, token) =>
        {
            CancellationTokenSource? source;

            lock (gate)
            {
                source = turnInterrupt;
            }

            using IPromptRetryBudget budget = Budget(source!);

            await foreach (PromptEngineEvent output in process.Compact(token))
            {
                if (output.Kind == PromptEngineEventKind.Failed)
                {
                    // A tool may report the compaction it was asked to stop as one that failed.
                    if (TurnInterrupted)
                    {
                        continue;
                    }

                    throw new PromptSessionException(output.Cause);
                }

                Watch(output, budget, source!);

                if (output.Event is PromptRetryEvent or PromptModelChangedEvent)
                {
                    this.output.Publish(output.Event);
                }

                if (output.Kind == PromptEngineEventKind.Session && output.Text != current.AiSessionId)
                {
                    Update(record => record with { AiSessionId = output.Text, ForkedFrom = null, ForkedAt = null });
                    await Persist(cancellation);
                }
            }

            return true;
        }, cancellation, true);

    /// <inheritdoc />
    public Task<PromptContext> GetContext(CancellationToken cancellation = default)
        => Operate((process, token) => process.GetContext(token), cancellation);

    /// <inheritdoc />
    public IAsyncEnumerable<PromptHistoryEntry> GetHistory(CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        return ReadHistory(cancellation);
    }

    private async IAsyncEnumerable<PromptHistoryEntry> ReadHistory([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        PromptSessionRecord record;

        lock (gate)
        {
            record = current;
        }

        IReadOnlyList<PromptSegment> segments = record.ToLink().Segments;

        for (int part = segments.Count - 1; part >= 0; part--)
        {
            if (segments[part].Conversation is null)
            {
                continue;
            }

            await using IAsyncEnumerator<PromptHistoryEntry> entries = chain.Read(EngineOf(segments[part]).Engine, segments[part], part, record.IsMoved, cancellation).GetAsyncEnumerator(cancellation);

            while (true)
            {
                try
                {
                    if (!await entries.MoveNextAsync())
                    {
                        break;
                    }
                }
                catch (IOException exception)
                {
                    throw new PromptSessionException($"The conversation could not be read: {exception.Message}", exception);
                }

                yield return entries.Current is { Event: PromptToolCallEvent call } entry ? entry with { Event = call.Unified() } : entries.Current;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
        => _ = Close(true).ContinueWith(static task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <summary>
    /// Takes over what is known of the instructions the conversation holds, for a branch of a session whose conversation it continues.
    /// </summary>
    /// <param name="known">Whether the instructions of the conversation are known.</param>
    /// <param name="instructions">The instructions the conversation holds, or <see langword="null" /> for none.</param>
    internal void Inherit(bool known, string? instructions)
    {
        lock (gate)
        {
            instructionsKnown = known;
            knownInstructions = instructions;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
        => await Close(false);

    /// <summary>
    /// Runs the request in the main conversation, with the session responding to it meanwhile.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The events of the turn.</returns>
    /// <exception cref="PromptSessionStateException">The session is not waiting.</exception>
    private async IAsyncEnumerable<PromptEvent> Direct(PromptRun run, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (state != PromptSessionState.Waiting)
            {
                throw new PromptSessionStateException(state, $"A request can only be asked directly while the session is waiting, and it is {state.ToString().ToLowerInvariant()}. Wait for it, or ask in another mode.");
            }

            notes.AddRange(run.Notes);

            Enter(PromptSessionState.Responding);
        }

        try
        {
            await using IAsyncEnumerator<PromptEvent> events = Turn(run, cancellation).GetAsyncEnumerator(cancellation);

            while (true)
            {
                try
                {
                    if (!await events.MoveNextAsync())
                    {
                        break;
                    }
                }
                catch (Exception exception) when (exception is not (OperationCanceledException or ObjectDisposedException))
                {
                    log.WorkFailed(Id, exception);
                    output.Publish(new PromptFailureEvent { Failure = Described(exception), Exception = exception });
                    throw;
                }

                output.Publish(events.Current);
                yield return events.Current;
            }
        }
        finally
        {
            lock (gate)
            {
                Enter(PromptSessionState.Waiting);

                if (TaskResults() is { } results)
                {
                    queued.Add(results);
                }

                if (queued.Count > 0 && !disposed)
                {
                    Enter(PromptSessionState.Working);
                    pumping = Task.Run(Pump, CancellationToken.None);
                }
            }
        }
    }

    /// <summary>
    /// Mixes the request into the work of the AI and waits for it to answer through the respond tool.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>One message with the answer.</returns>
    /// <exception cref="PromptSessionStateException">The session is responding.</exception>
    /// <exception cref="NotSupportedException">The request has a tool of its own, which the turn it is mixed into does not take.</exception>
    private async IAsyncEnumerable<PromptEvent> Mixed(PromptRun run, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);

        CheckSchema(run.Schema);

        _ = run.Attachments.Prepare(run.Text, engine);

        string id = $"r{Guid.NewGuid():N}"[..13];
        Pending waiting = new(run.Schema);
        string shape = run.Schema is { } schema ? $" as an object that follows this JSON Schema: {schema.GetRawText()}" : " as text";
        string text = $"Request {id}: {run.Text}\n\nAnswer this request by calling the {respondName} tool with request_id \"{id}\" and your answer{shape}. Carry on with the rest of your work: the answer goes through the tool and not through your message.";

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            pending[id] = waiting;
        }

        string answer;

        try
        {
            await Deliver(new Queued(text, run.Attachments, id, run.Notes), false, cancellation);
            answer = await waiting.Completion.Task.WaitAsync(cancellation);
        }
        finally
        {
            lock (gate)
            {
                pending.Remove(id);
            }
        }

        yield return new PromptMessageEvent { Text = answer };
    }

    /// <summary>
    /// Runs the request in a fork of the conversation, which is thrown away afterwards.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The events of the fork's turn.</returns>
    private async IAsyncEnumerable<PromptEvent> Forked(PromptRun run, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);

        PromptSession fork = await Branch(null, cancellation, false, temporary: true) as PromptSession ?? throw new InvalidOperationException("A fork of a session is a session of the same kind.");

        try
        {
            await foreach (PromptEvent forked in fork.Direct(run with { Mode = PromptRequestMode.Direct }, cancellation))
            {
                yield return forked;
            }
        }
        finally
        {
            await fork.DisposeAsync();

            try
            {
                await service.Delete(fork.Id);
            }
            catch (Exception exception) when (exception is PromptSessionException or ArgumentException or IOException)
            {
            }
        }
    }

    /// <summary>
    /// Gives input to the AI at once: into the work it is doing when its process takes it, and otherwise as input that waits for the next piece of work.
    /// </summary>
    /// <param name="item">The input.</param>
    /// <param name="fromTool">Whether a tool of the AI gives the input while a request is being answered, which is accepted in the state the session is responding in: it is steered into the work the AI is doing, and otherwise waits until the request is over.</param>
    /// <param name="cancellation">Cancels the delivery.</param>
    /// <returns>A task that completes when the input was written to the running AI process, or was queued for the next work, which is before the AI acts on it.</returns>
    /// <exception cref="PromptSessionStateException">The session is responding and the input does not come from a tool.</exception>
    private async Task Deliver(Queued item, bool fromTool = false, CancellationToken cancellation = default)
    {
        IPromptProcess? target = null;
        PromptModel? model;
        IReadOnlyDictionary<string, string> modelSettings;
        string[] told;
        string id = Guid.NewGuid().ToString();

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (state == PromptSessionState.Responding && !fromTool)
            {
                throw new PromptSessionStateException(state, "The session is responding to a request and takes no input until it is waiting again.");
            }

            notes.AddRange(item.Notes);

            if (state is PromptSessionState.Working or PromptSessionState.Responding && workProcess is { } running && !(engine.NeedsFiles && item.Attachments.Count > 0))
            {
                target = running;
            }

            if (target is null)
            {
                Queue(item);
                return;
            }

            model = current.Model;
            modelSettings = current.ModelSettings;
            told = [.. notes.Skip(notesInFlight)];
            notes.RemoveRange(notesInFlight, told.Length);
            delivered.Add(item);
            unread.Add(new Unread(id, [item], told, fromTool));
        }

        (string prompt, IReadOnlyList<PromptAttachment> binary) = item.Attachments.Count == 0 ? (item.Text, item.Attachments) : item.Attachments.Prepare(item.Text, engine);
        bool taken = false;

        try
        {
            taken = await target.Steer(new PromptInput { Id = id, Text = prompt, Attachments = binary, Model = model?.Id ?? string.Empty, Settings = modelSettings, Notes = told }, cancellation);
        }
        catch (Exception)
        {
            // When the turn has ended meanwhile the input waits again already, so the caller is not told that it failed.
            if (Withdraw(id))
            {
                throw;
            }

            return;
        }

        log.Steered(Id, taken);

        if (taken)
        {
            return;
        }

        lock (gate)
        {
            if (!Withdraw(id))
            {
                return;
            }

            if (state == PromptSessionState.Responding && !fromTool)
            {
                throw new PromptSessionStateException(state, "The session is responding to a request and takes no input until it is waiting again.");
            }

            if (!disposed)
            {
                Queue(item);
            }
        }
    }

    /// <summary>
    /// Takes input back that was handed to a process but did not arrive: it is no longer delivered, and its notes wait again.
    /// </summary>
    /// <param name="id">The identifier the input was handed over with.</param>
    /// <returns><see langword="false" /> when it is no longer this call's to take back, as the end of the turn already dealt with it.</returns>
    private bool Withdraw(string id)
    {
        lock (gate)
        {
            if (unread.Find(entry => entry.Id == id) is not { } entry)
            {
                return false;
            }

            unread.Remove(entry);
            delivered.RemoveAll(entry.Items.Contains);
            notes.AddRange(entry.Told);
            return true;
        }
    }

    /// <summary>
    /// Adds input to what waits for the AI and starts the pump when the session was waiting. The caller holds the lock.
    /// </summary>
    /// <param name="item">The input.</param>
    private void Queue(Queued item)
    {
        queued.Add(item);

        if (state == PromptSessionState.Waiting)
        {
            Enter(PromptSessionState.Working);
            pumping = Task.Run(Pump, CancellationToken.None);
        }
    }

    // What the AI did not hear of the tasks that ended, as input, when the session is to go on with it. The caller holds the lock.
    private Queued? TaskResults()
    {
        if (disposed || isHelper || !settings.IsTaskFollowUpAllowed)
        {
            return null;
        }

        IReadOnlyList<string> reports = tasks.TakeUnreported();
        return reports.Count == 0 ? null : new Queued(string.Join("\n\n", [followUpText, .. reports]), [], null, []);
    }

    private void OnTaskStarted(string id, string description)
    {
        lock (gate)
        {
            current = current with { Tasks = [.. current.Tasks.Where(task => task.Id != id), Stored(id, description, PromptStoredTaskState.Running)] };
        }

        RequestSave();
    }

    private void OnTaskEnded(PromptTaskEvent ended)
    {
        lock (gate)
        {
            // A task that the end of the session stops stays stored as running, for the next load to tell of.
            if (!tasksClosing)
            {
                current = current with { Tasks = [.. current.Tasks.Where(task => task.Id != ended.Id || task.State != PromptStoredTaskState.Running)] };
            }
        }

        output.Publish(ended);
        RequestSave();

        lock (gate)
        {
            if (state == PromptSessionState.Waiting && TaskResults() is { } results)
            {
                Queue(results);
            }
        }
    }

    private void Remember(IReadOnlyList<(string Id, string Description)> stopped)
    {
        if (stopped.Count == 0)
        {
            return;
        }

        lock (gate)
        {
            current = current with { Tasks = [.. current.Tasks.Where(task => !stopped.Any(gone => gone.Id == task.Id)), .. stopped.Select(gone => Stored(gone.Id, gone.Description, PromptStoredTaskState.Stopped))] };
        }

        RequestSave();
    }

    private PromptStoredTask Stored(string id, string description, PromptStoredTaskState kept)
    {
        string line = description.ReplaceLineEndings(" ");
        return new PromptStoredTask { Id = id, Description = line[..Math.Min(200, line.Length)], State = kept };
    }

    // What the AI believes of its work that is no longer so.
    private IEnumerable<string> LostWork(PromptSessionRecord record)
    {
        if (record.EndedBecause is { } reason)
        {
            yield return $"Your previous work was stopped by the application's library and not by the user, because: {reason}\nDo not take it that the user interrupted you, even where the conversation says so.";
        }

        if (Named(record, PromptStoredTaskState.Stopped) is { } stopped)
        {
            yield return $"The user interrupted you, which also stopped these background tasks before they finished: {stopped}. They are not running any more.";
        }

        if (Named(record, PromptStoredTaskState.Lost) is { } lost)
        {
            yield return $"These background tasks were running when this session was last closed and can no longer be followed: {lost}. The task tools do not know them. A shell command among them may still be running, so check before you start it again.";
        }
    }

    private string? Named(PromptSessionRecord record, PromptStoredTaskState kept)
    {
        string[] named = [.. record.Tasks.Where(task => task.State == kept).Select(task => $"{task.Id} ({task.Description})")];
        return named.Length == 0 ? null : string.Join("; ", named);
    }

    /// <summary>
    /// Changes the state and reports it. The caller holds the lock.
    /// </summary>
    /// <param name="next">The new state.</param>
    private void Enter(PromptSessionState next)
    {
        state = next;
        log.State(Id, next);

        output.Publish(new PromptStateEvent { State = next });
    }

    /// <summary>
    /// Gives the input that waits to the AI as work, one piece after the other, until none is left.
    /// </summary>
    /// <returns>A task that completes when the session is waiting again.</returns>
    private async Task Pump()
    {
        while (true)
        {
            List<Queued> items;

            lock (gate)
            {
                if (queued.Count == 0 && TaskResults() is { } results)
                {
                    queued.Add(results);
                }

                if (queued.Count == 0 || disposed)
                {
                    queued.Clear();
                    Enter(PromptSessionState.Waiting);
                    return;
                }

                items = [.. queued];
                queued.Clear();
                delivered.Clear();
                delivered.AddRange(items);
            }

            Exception? failure = null;

            try
            {
                await foreach (PromptEvent produced in Turn(new PromptRun { Text = string.Join("\n\n", items.Select(item => item.Text)), Attachments = [.. items.SelectMany(item => item.Attachments)] }, closing.Token))
                {
                    output.Publish(produced);
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
            {
                failure = new ObjectDisposedException(nameof(PromptSession));
            }
            catch (Exception exception)
            {
                failure = exception;
                log.WorkFailed(Id, exception);
                output.Publish(new PromptFailureEvent { Failure = Described(exception), Exception = exception });
            }

            lock (gate)
            {
                foreach (Queued item in delivered.Where(item => item.Request is not null))
                {
                    if (pending.TryGetValue(item.Request!, out Pending? waiting))
                    {
                        waiting.Completion.TrySetException(failure ?? new PromptSessionException("The AI finished its work without answering the request."));
                    }
                }

                delivered.Clear();
            }
        }
    }

    private PromptFailure Described(Exception exception)
        => (exception as PromptSessionException)?.Failure ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = exception.Message };

    /// <summary>
    /// Gets the tool the AI answers mixed requests with, made when it is first needed.
    /// </summary>
    /// <returns>The tool.</returns>
    private PromptTool AskTool()
        => askTool ??= libraryTools.CreateAsk(Ask);

    private Task GiveImage(string path, PromptAttachment image, CancellationToken cancellation = default)
    {
        _ = new[] { image }.Prepare(string.Empty, engine);
        return Deliver(new Queued($"Here is the image {path} you asked to see.", [image], null, [imageNote]), true, cancellation);
    }

    /// <summary>
    /// Makes this session the helper of another, which cannot hand tasks on and works in the session storage, the cache and the temporary folder of the other.
    /// </summary>
    /// <param name="sharedSession">The session storage of the session the helper works for, which the helper does not clear when it ends.</param>
    /// <param name="sharedCache">The cache of that session.</param>
    /// <param name="sharedWorkspaceTemp">The temporary folder in the workspace of that session.</param>
    /// <param name="sharedGrants">The folders that session may read outside its workspace, which the helper may too, as they change.</param>
    /// <returns>A task that completes when the helper is set up.</returns>
    internal async Task BecomeHelper(IStore sharedSession, IStore sharedCache, IWorkspaceTemp sharedWorkspaceTemp, ReadGrants sharedGrants)
    {
        IStoragePool unused;

        lock (gate)
        {
            isHelper = true;
            sessionStore = sharedSession;
            cacheStore = sharedCache;
            workspaceTemp = sharedWorkspaceTemp;
            grants = sharedGrants;
            ownsPool = false;
            unused = pool;
        }

        await unused.DisposeAsync();
    }

    private PromptHelper? Chosen(string? name)
    {
        lock (gate)
        {
            if (turnDelegation == PromptDelegation.Off)
            {
                throw new InvalidOperationException("Handing tasks to helpers is switched off.");
            }

            if (name is null)
            {
                return turnDelegation == PromptDelegation.ChoicesOnly ? throw new InvalidOperationException($"Name a helper: {string.Join(", ", turnHelpers.Select(helper => helper.Name))}.") : null;
            }

            return turnHelpers.FirstOrDefault(helper => string.Equals(helper.Name, name, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException(turnHelpers.Count == 0 ? "There is no helper to choose by name." : $"There is no helper named '{name}'. The helpers are: {string.Join(", ", turnHelpers.Select(helper => helper.Name))}.");
        }
    }

    private async Task<string> Delegate(string task, bool shareContext, string? name, CancellationToken cancellation)
    {
        // Read before waiting for a place, so that a later prompt's choices do not apply to this call.
        PromptHelper? choice = Chosen(name);
        await delegating.WaitAsync(cancellation);

        try
        {
            PromptHelperRoute? route = choice is null ? null : service.Route(choice.Setup);

            // A helper of another provider cannot continue the conversation itself, so it is handed over to it.
            bool handing = shareContext && route is not null && route.Service.Engine.Provider != engine.Provider;
            IPromptToolService owner = route?.Service ?? service;
            PromptSession helper;

            if (shareContext && !handing)
            {
                helper = await Branch(null, cancellation, false, null, route, true) as PromptSession ?? throw new InvalidOperationException("A fork of a session is a session of the same kind.");
            }
            else
            {
                PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
                PromptSessionRecord source;

                lock (gate)
                {
                    source = current;
                }

                helper = await owner.Create(new PromptToolServiceOptions { ApiKey = route is null ? apiKey : route.ApiKey, Setup = route is null ? source.Setup : route.Setup, WorkspacePath = source.WorkingFolder }, cancellation) as PromptSession ?? throw new InvalidOperationException("A session of the provider is a session of the same kind.");

                try
                {
                    snapshot.CopyTo(helper.settings);

                    if (handing)
                    {
                        Generalize(snapshot, helper.settings);
                        helper.TakeOver(source);
                    }
                }
                catch
                {
                    await Discard(helper, owner);
                    throw;
                }
            }

            try
            {
                // A helper does not delegate, so it has no use for the choices and their keys.
                helper.settings.Helpers = [];

                if (choice is not null)
                {
                    helper.settings.Model = choice.Model;
                    helper.settings.Effort = choice.Effort;
                }

                IStore sharedSession;
                IStore sharedCache;
                IWorkspaceTemp shared;
                string asked;

                lock (gate)
                {
                    sharedSession = sessionStore;
                    sharedCache = cacheStore;
                    shared = WorkspaceTempOf();
                    asked = turnText ?? string.Empty;
                }

                await helper.BecomeHelper(sharedSession, sharedCache, shared, grants);
                string answer = await helper.Request(shareContext ? $"{sharedNote}\n\nThe request the other AI is working on now:\n{asked}\n\nYour task:\n{task}" : $"{delegatedNote}\n\n{task}", null, cancellation);

                return answer.Length > 0 ? answer : "(the helper gave no answer)";
            }
            finally
            {
                lock (gate)
                {
                    usage = usage.Plus(helper.Usage);
                }

                await Discard(helper, owner);
            }
        }
        finally
        {
            delegating.Release();
        }
    }

    // Makes a new session one that continues another's, on whatever provider it runs on.
    private void TakeOver(PromptSessionRecord source)
    {
        List<PromptSegment> segments = [.. source.ToLink().Segments.Where(segment => segment.Conversation is not null)];

        if (segments.Count == 0)
        {
            return;
        }

        lock (gate)
        {
            current = current with { Earlier = segments, Handover = Guid.NewGuid().ToString("N")[..12], Since = 0, Received = false, IsMoved = true };
            historyDue = true;
        }
    }

    private async Task Discard(PromptSession helper, IPromptToolService owner)
    {
        await helper.DisposeAsync();

        try
        {
            await owner.Delete(helper.Id);
        }
        catch (Exception exception) when (exception is PromptSessionException or ArgumentException or IOException)
        {
        }
    }

    private async Task<PromptAnswer> Ask(PromptQuestion question, CancellationToken cancellation)
        => settings.Asker is { } asker ? await asker(question, cancellation) : throw new InvalidOperationException("No one is available to answer questions right now.");

    private PromptTool RespondTool()
        => respondTool ??= PromptTool.Create<RespondInput, string>(respondName, "Answers a request that came with an identifier. Give the identifier as request_id and the answer, which is an object when the request says it follows a schema. The answer is recorded and you carry on with your work.", (input, _) => Task.FromResult(Answer(input)));

    /// <summary>
    /// Records an answer the AI gave through the respond tool.
    /// </summary>
    /// <param name="input">What the AI gave.</param>
    /// <returns>The reply to the AI.</returns>
    /// <exception cref="ArgumentException">No such request is waiting, or the answer does not fit what was asked, which the AI is told so that it can answer again.</exception>
    private string Answer(RespondInput input)
    {
        Pending? waiting;

        lock (gate)
        {
            pending.TryGetValue(input.RequestId, out waiting);
        }

        if (waiting is null)
        {
            throw new ArgumentException($"No request with the identifier '{input.RequestId}' is waiting for an answer.");
        }

        if (waiting.Schema is { } schema)
        {
            if (input.Answer.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("The answer has to be an object that follows the schema of the request.");
            }

            (string read, string? problem) = schemas.Read(schema, input.Answer.GetRawText());

            if (problem is not null)
            {
                throw new ArgumentException($"The answer does not follow the schema of the request:\n{problem}");
            }

            waiting.Completion.TrySetResult(read);
        }
        else
        {
            waiting.Completion.TrySetResult(input.Answer.ValueKind == JsonValueKind.String ? input.Answer.GetString() ?? string.Empty : input.Answer.GetRawText());
        }

        return "Recorded.";
    }

    private async Task<TurnStart?> Begin(PromptRun run, CancellationToken running, CancellationToken persisting)
    {
        try
        {
            PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
            await Select(snapshot, running);
            Update(record => Merge(record, snapshot));
            await PersistConfiguration(running);

            PromptSessionRecord effective;
            List<string> given;
            int told;

            lock (gate)
            {
                effective = current;
                told = notes.Count;
                notesInFlight = told;
                given = [.. LostWork(effective), .. notes];

                if (engine.KeepsInstructions && effective.AiSessionId is not null && (instructionsKnown ? knownInstructions != effective.Instructions : effective.Instructions is not null))
                {
                    given.Add(effective.Instructions is null ? "The additional instructions given earlier in this conversation no longer apply." : $"The additional instructions for this conversation have changed. From now on follow these, in place of any given earlier:\n\n{effective.Instructions}");
                }
            }

            ToolEndpoint? endpoint = await Serve(snapshot, running);
            await WriteHistory(running);
            string? handed = await HandOver(effective, run, running);
            return new TurnStart(effective, run.Schema is { } formatted ? engine.FormatSchema(formatted) : null, endpoint, engine.CanPersist, given, told, handed);
        }
        catch (OperationCanceledException) when (running.IsCancellationRequested && !persisting.IsCancellationRequested)
        {
            return null;
        }
    }

    private (IPromptEngine Engine, IPromptToolService Service, string? ApiKey) EngineOf(PromptSegment segment)
    {
        if (segment.Provider == engine.Provider)
        {
            return (engine, service, apiKey);
        }

        PromptHelperRoute route = service.Route(segment.Setup ?? throw new PromptSessionException("The session was stored without the setup of one of the providers it ran on."));
        return (route.Service.Engine, route.Service, route.ApiKey);
    }

    // The entries of the segments from one place on, oldest first.
    private async Task<List<PromptHistoryEntry>> Past(PromptSessionRecord record, int from, CancellationToken cancellation = default)
    {
        IReadOnlyList<PromptSegment> segments = record.ToLink().Segments;
        List<PromptHistoryEntry> entries = [];

        try
        {
            for (int part = segments.Count - 1; part >= from; part--)
            {
                await foreach (PromptHistoryEntry entry in chain.Read(EngineOf(segments[part]).Engine, segments[part], part, record.IsMoved, cancellation))
                {
                    entries.Add(entry);
                }
            }
        }
        catch (IOException exception)
        {
            throw new PromptSessionException($"The conversation could not be read: {exception.Message}", exception);
        }

        entries.Reverse();
        return entries;
    }

    private async Task<string?> HandOver(PromptSessionRecord record, PromptRun run, CancellationToken cancellation = default)
    {
        if (record.Handover is not { } id || record.Received)
        {
            return null;
        }

        // What the current conversation holds itself, from a prompt that failed, is not handed to it again.
        List<PromptHistoryEntry> entries = await Past(record with { AiSessionId = null, ForkedFrom = null }, record.Since, cancellation);
        int used = handover.Tokens(record.Instructions ?? string.Empty) + handover.Tokens(run.Text)
            + servedTools.Sum(tool => handover.Tokens($"{tool.Name}{tool.Description}{tool.InputSchema.GetRawText()}"))
            + run.Attachments.Sum(file => file.MediaType.StartsWith("image/", StringComparison.Ordinal) ? 1600 : file.Content.Length / 16);

        return handover.Write(id, entries, record.Since > 0, handover.Budget(record.Model?.ContextLimit, used), $"{libraryTools.SessionName}/{historyName}");
    }

    // The session storage does not outlive the session object, so what a moved session can look up is written again when it is loaded.
    private async Task WriteHistory(CancellationToken cancellation = default)
    {
        PromptSessionRecord record;

        lock (gate)
        {
            if (!historyDue)
            {
                return;
            }

            record = current;
        }

        try
        {
            await sessionStore.WriteText(historyName, handover.Document(await Past(record, 0, cancellation)), cancellation);
        }
        catch (Exception exception) when (exception is IOException or PromptSessionException)
        {
            // The handover still says what matters most.
            log.StorageProblem(Id, $"The history of the session could not be written: {exception.Message}");
        }

        lock (gate)
        {
            historyDue = false;
        }
    }

    private async Task Received(string id, CancellationToken cancellation = default)
    {
        lock (gate)
        {
            if (current.Handover != id || current.Received)
            {
                return;
            }

            current = current with { Received = true };
        }

        await Persist(cancellation);
    }

    // Makes another provider, or another sign in of the same one, what the session runs on from now.
    private void Adopt(PromptSessionRecord record, IPromptToolService owner, string? key)
    {
        IReadOnlyDictionary<string, string> described;

        lock (gate)
        {
            service = owner;
            engine = owner.Engine;
            apiKey = key;
            record = record with { Tasks = current.Tasks, EndedBecause = current.EndedBecause };
            current = record;
            persisted = record;
            selected = null;
            said = [];
            instructionsKnown = false;
            knownInstructions = null;
            spawnedFrom = null;
            descriptors = described = Describe(record);
        }

        output.Publish(new PromptDescriptorsEvent { Descriptors = described });
    }

    // A model or effort level asked for by name belongs to its provider, so another one goes by the general choice.
    private void Generalize(PromptSessionSettingsSnapshot snapshot, PromptSessionSettings target)
    {
        if (snapshot.Model.Name is not null)
        {
            target.Model = snapshot.Model.Capability;
        }

        if (snapshot.Effort.Level is not null)
        {
            target.Effort = snapshot.Effort.Effort ?? PromptEffort.High;
        }
    }

    // The record as one that runs on another provider, whose model is still to be chosen.
    private PromptSessionRecord On(PromptSessionRecord record, IPromptEngine next, PromptSegment segment)
    {
        PromptSessionRecord on = record with { Engine = next, Setup = segment.Setup, AiSessionId = segment.AiSessionId, ForkedFrom = segment.ForkedFrom, ForkedAt = segment.ForkedAt, Handover = segment.Handover, Since = segment.Since, Received = segment.Received };
        return next.Provider == record.Engine.Provider ? on : on with { Model = null, ModelSettings = new Dictionary<string, string>(), ModelChoice = null, ModelVersion = null, EffortLevel = null, RanModel = null, RanVersion = null, NativeSearch = false };
    }

    // The record as it is after a move to another provider: back in a conversation the provider had, or in a new one.
    private PromptSessionRecord Moved(PromptSessionRecord record, PromptHelperRoute route)
    {
        IPromptEngine next = route.Service.Engine;
        List<PromptSegment> segments = [.. record.ToLink().Segments];

        // A conversation the tool never made holds nothing.
        if (segments[^1].Conversation is null)
        {
            segments.RemoveAt(segments.Count - 1);
        }

        int known = segments.FindLastIndex(segment => segment.Provider == next.Provider && segment.Received && segment.Conversation is not null);
        PromptSegment entered;

        if (known >= 0 && known == segments.Count - 1)
        {
            entered = segments[known] with { Setup = route.Setup };
            segments.RemoveAt(known);
        }
        else
        {
            PromptSegment? resumed = known >= 0 ? segments[known] : null;
            string? id = segments.Count == 0 ? null : Guid.NewGuid().ToString("N")[..12];
            entered = new() { Provider = next.Provider, Setup = route.Setup, AiSessionId = resumed?.AiSessionId, ForkedFrom = resumed?.ForkedFrom, ForkedAt = resumed?.ForkedAt, Handover = id, Since = known + 1, Received = id is null };
        }

        return On(record, next, entered) with { Earlier = segments, IsMoved = true };
    }

    private void CheckMovable()
    {
        lock (gate)
        {
            if (state != PromptSessionState.Waiting)
            {
                throw new PromptSessionStateException(state, $"A session can only be moved while it is waiting, and it is {state.ToString().ToLowerInvariant()}.");
            }

            if (tasks.IsBusy)
            {
                throw new PromptSessionStateException(state, "A session cannot be moved while background tasks of it run.");
            }
        }
    }

    /// <inheritdoc />
    public async Task Switch(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ObjectDisposedException.ThrowIf(Disposed, this);

        CheckMovable();

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token);

        try
        {
            ObjectDisposedException.ThrowIf(Disposed, this);

            CheckMovable();

            PromptHelperRoute route = service.Route(setup);
            PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
            PromptSessionRecord source;

            lock (gate)
            {
                source = Merge(current, snapshot);
            }

            bool moving = route.Service.Engine.Provider != engine.Provider;

            if (moving)
            {
                // A conversation that is left behind has to be one of its own, not one the tool was yet to make.
                PromptBranch own = await engine.Materialize(Guarded(source.ToStart(apiKey, null, null)), linked.Token);
                source = source with { AiSessionId = own.AiSessionId, ForkedFrom = own.ForkedFrom, ForkedAt = own.ForkedAt };
            }

            PromptSessionRecord next = moving ? Moved(source, route) : source with { Engine = route.Service.Engine, Setup = route.Setup };

            await store.Save(next.ToLink(), linked.Token);
            await Release(true);
            Adopt(next, route.Service, route.ApiKey);

            if (moving)
            {
                Generalize(snapshot, settings);

                lock (gate)
                {
                    historyDue = next.Earlier.Count > 0;
                }

                await WriteHistory(linked.Token);
            }

            log.Moved(Id, moving ? $"moved to {engine.Identifier}" : "given another sign in");
        }
        finally
        {
            turn.Release();
        }
    }

    private void Delivered(TurnStart start)
    {
        lock (gate)
        {
            // Not when this work was ended too, as that is yet to be told.
            string? told = turnFailure is null && current.EndedBecause == start.Record.EndedBecause ? null : current.EndedBecause;
            current = current with { EndedBecause = told, Tasks = [.. current.Tasks.Where(task => task.State == PromptStoredTaskState.Running || !start.Record.Tasks.Contains(task))] };

            notes.RemoveRange(0, Math.Min(start.Told, notes.Count));
            notesInFlight = 0;
            instructionsKnown = true;
            knownInstructions = start.Record.Instructions;
        }

        if (start.Record.EndedBecause is not null || start.Record.Tasks.Any(task => task.State != PromptStoredTaskState.Running))
        {
            RequestSave();
        }
    }

    private void CheckSchema(JsonElement? schema)
    {
        if (schema is not { } given)
        {
            return;
        }

        if (!IsObjectSchema(given))
        {
            throw new ArgumentException("The schema must describe a JSON object, which the AI tools require of structured output.", nameof(schema));
        }

        schemas.Check(given);
    }

    private string Asked(JsonElement schema)
        => $"Answer with a single JSON object that follows this JSON Schema and nothing else: no code fence and no commentary.\n{schema.GetRawText()}";

    // Asked in the words of a new input, so it goes to the conversation as one.
    private string Correction(string problem)
        => $"Your answer does not follow the JSON Schema it was asked in:\n{problem}\nCorrect only the answer: reply with the whole corrected answer as one JSON object that follows the schema, without doing the rest of the work again.";

    private bool IsObjectSchema(JsonElement schema)
        => schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String && type.GetString() == "object";

    private async IAsyncEnumerable<PromptEngineEvent> Run(TurnStart start, string prompt, IReadOnlyList<PromptAttachment> attachments, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        string promptId = Guid.NewGuid().ToString();
        PromptInput prompting = new() { Id = promptId, Text = prompt, Attachments = attachments, Schema = start.Schema, Model = start.Record.Model?.Id ?? string.Empty, Settings = start.Record.ModelSettings, Notes = start.Notes };

        if (engine.CanPersist)
        {
            bool keep = start.Persistent;

            if (!keep)
            {
                await Release(false);
            }

            IPromptProcess? before = live;
            IPromptProcess process = keep ? await Open(start.Record, start.Schema, start.Endpoint) : await Launch(start.Record, start.Schema, start.Endpoint, cancellation);
            bool reused = keep && before is not null && ReferenceEquals(before, process);
            (string? folder, IReadOnlyList<string> files) = engine.NeedsFiles && attachments.Count > 0 ? await WriteFiles(attachments, cancellation) : (null, []);
            bool handed;

            lock (gate)
            {
                if (state == PromptSessionState.Working && queued.Count > 0)
                {
                    List<Queued> joined = [.. queued.Where(item => item.Attachments.Count == 0)];

                    if (joined.Count > 0)
                    {
                        string[] told = [.. joined.SelectMany(item => item.Notes)];

                        foreach (string note in told)
                        {
                            int index = notes.LastIndexOf(note);

                            if (index >= notesInFlight)
                            {
                                notes.RemoveAt(index);
                            }
                        }

                        prompting = prompting with { Text = string.Join("\n\n", [prompting.Text, .. joined.Select(item => item.Text)]), Notes = [.. prompting.Notes, .. told] };
                        queued.RemoveAll(joined.Contains);
                        delivered.AddRange(joined);
                        unread.Add(new Unread(promptId, joined, told, false));
                    }
                }

                // Under the lock, so that an interrupt either sees the process or has cancelled by now.
                handed = !cancellation.IsCancellationRequested;

                if (handed)
                {
                    active = process;
                    workProcess = process;
                }
            }

            PromptInput sent = files.Count > 0 ? prompting with { Attachments = [], Files = files } : prompting;
            IAsyncEnumerator<PromptEngineEvent> events = process.Run(sent, cancellation).GetAsyncEnumerator(cancellation);

            try
            {
                cancellation.ThrowIfCancellationRequested();
                bool first = true;

                while (await events.MoveNextAsync())
                {
                    PromptEngineEvent output = events.Current;

                    if (first && reused && output.Kind == PromptEngineEventKind.Failed && !process.IsRunning && !cancellation.IsCancellationRequested && !TurnInterrupted)
                    {
                        await events.DisposeAsync();
                        process = await Open(start.Record, start.Schema, start.Endpoint);
                        lock (gate)
                        {
                            active = process;
                            workProcess = process;
                        }

                        events = process.Run(sent, cancellation).GetAsyncEnumerator(cancellation);
                        reused = false;
                        continue;
                    }

                    first = false;
                    yield return output;
                }
            }
            finally
            {
                await events.DisposeAsync();

                lock (gate)
                {
                    workProcess = null;
                }

                active = null;

                if (!keep)
                {
                    await process.DisposeAsync();
                }
                else if (handed && (cancellation.IsCancellationRequested || TurnForced))
                {
                    await Release(true);
                }

                if (folder is not null && Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }
        else
        {
            await Release(false);
            await foreach (PromptEngineEvent output in attachments.Count == 0 ? runner.Run(engine, engine.CreateStart(Guarded(start.Record.ToStart(apiKey, start.Schema, start.Endpoint))), engine.Plain(prompting), cancellation) : RunWithAttachments(start, prompting, cancellation))
            {
                yield return output;
            }
        }
    }

    private async IAsyncEnumerable<PromptEngineEvent> RunWithAttachments(TurnStart start, PromptInput prompting, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        (string? folder, IReadOnlyList<string> files) = engine.NeedsFiles ? await WriteFiles(prompting.Attachments, cancellation) : (null, []);

        try
        {
            await foreach (PromptEngineEvent output in runner.Run(engine, engine.CreateAttachmentStart(Guarded(start.Record.ToStart(apiKey, start.Schema, start.Endpoint, files))), engine.Frame(prompting with { Files = files }), cancellation))
            {
                yield return output;
            }
        }
        finally
        {
            if (folder is not null && Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    private async Task<(string Folder, IReadOnlyList<string> Files)> WriteFiles(IReadOnlyList<PromptAttachment> attachments, CancellationToken cancellation = default)
    {
        string folder = Path.Combine(Path.GetTempPath(), $"attachments-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        List<string> files = [];

        foreach ((PromptAttachment attachment, int index) in attachments.Select((attachment, index) => (attachment, index)))
        {
            string path = Path.Combine(folder, $"attachment-{index}{attachment.MediaType.ToExtension()}");
            await File.WriteAllBytesAsync(path, attachment.Content, cancellation);
            files.Add(path);
        }

        return (folder, files);
    }

    private async Task<IPromptProcess> Launch(PromptSessionRecord record, string? schema, ToolEndpoint? endpoint, CancellationToken cancellation = default)
    {
        Version? version = await Supported(cancellation);
        PromptEngineStart given = Guarded(record.ToStart(apiKey, schema, endpoint)) with { ToolVersion = version, Trace = log.Trace(Id) };
        await engine.Prepare(given, cancellation);
        log.ProcessStarted(Id, engine.Identifier);
        return runner.Open(engine, engine.CreatePersistentStart(given), given);
    }

    private async Task<Version?> Supported(CancellationToken cancellation = default)
    {
        Version? version = await engine.ReadVersion(false, cancellation);

        // The tool may have been updated since it was read.
        if (version is not null && engine.Support?.Refusal(engine.Identifier, version) is not null)
        {
            version = await engine.ReadVersion(true, cancellation);
        }

        return version is not null && engine.Support?.Refusal(engine.Identifier, version) is { } refusal ? throw new PromptSessionException(new PromptFailure { Kind = PromptFailureKind.ToolMissing, Message = refusal, Code = "unsupported_version", IsRetryable = false }) : version;
    }

    private async Task<IPromptProcess> Open(PromptSessionRecord effective, string? schema, ToolEndpoint? endpoint)
    {
        if (live is { IsRunning: true } running && spawnedFrom is { } started && started.SameProcess(effective) && (engine.SchemaPerTurn || spawnedSchema == schema) && spawnedTools == endpoint)
        {
            return running;
        }

        await Release(true);
        spawnedFrom = effective;
        spawnedSchema = schema;
        spawnedTools = endpoint;
        live = await Launch(effective, schema, endpoint);
        return live;
    }

    private async Task<IPromptSession> Branch(PromptHistoryPoint? at, CancellationToken cancellation = default, bool exclusive = true, Func<PromptEngineStart, CancellationToken, Task<PromptBranch>>? branching = null, PromptHelperRoute? route = null, bool temporary = false)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        if (exclusive)
        {
            await turn.WaitAsync(linked.Token);
        }

        try
        {
            ObjectDisposedException.ThrowIf(Disposed, this);

            PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
            PromptSessionRecord source;

            lock (gate)
            {
                source = Merge(current, snapshot);
            }

            IReadOnlyList<PromptSegment> segments = source.ToLink().Segments;
            int part = at?.Part ?? segments.Count - 1;
            PromptSegment chosen = part >= 0 && part < segments.Count ? segments[part] : throw new PromptSessionException("The session has no conversation at that entry.");

            if (at is not null && chosen.Conversation is null)
            {
                throw new PromptSessionException("The session has no conversation to branch at a point of.");
            }

            (IPromptEngine held, IPromptToolService owner, string? key) = EngineOf(chosen);
            bool moving = held.Provider != engine.Provider;
            PromptSessionRecord basis = On(source, held, chosen);

            if (route is not null)
            {
                (held, owner, key) = (route.Service.Engine, route.Service, route.ApiKey);
            }

            PromptBranch branch = chosen.Conversation is null ? new PromptBranch() : branching is not null ? await branching(Guarded(basis.ToStart(key, null, null)), linked.Token) : await held.Branch(Guarded(basis.ToStart(key, null, null)), at is { } point ? point with { Part = 0 } : null, linked.Token);
            if (!temporary && source.IsMoved && branch is { AiSessionId: null, ForkedFrom: not null })
            {
                branch = await held.Materialize(Guarded((basis with { AiSessionId = null, ForkedFrom = branch.ForkedFrom, ForkedAt = branch.ForkedAt }).ToStart(key, null, null)), linked.Token);
            }

            Guid id = Guid.NewGuid();
            string folder = source.WorkspacePath ?? store.GetWorkspaceFolder(id);
            Directory.CreateDirectory(folder);

            IPromptSession fork;

            try
            {
                // A fork that is thrown away again never goes back to an earlier conversation, so it needs no copy of one.
                IReadOnlyList<PromptSegment> before = temporary ? [.. segments.Take(part)] : await Copies(source, [.. segments.Take(part)], linked.Token);
                PromptSessionLink link = basis.ToLink() with { Id = id, LastLoaded = Time.GetUtcNow(), WorkingFolder = folder, AiSessionId = branch.AiSessionId, ForkedFrom = branch.ForkedFrom, ForkedAt = branch.ForkedAt, Earlier = before, Retired = [], Tasks = [.. basis.Tasks.Where(task => task.State != PromptStoredTaskState.Running)] };
                link = route is null ? link : link with { Setup = route.Setup };
                await store.Save(link, linked.Token);
                fork = opener.Open(link, owner, held, key);
            }
            catch
            {
                if (source.WorkspacePath is null && Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }

                throw;
            }

            if (fork is PromptSession inheriting && !moving && part == segments.Count - 1)
            {
                lock (gate)
                {
                    inheriting.Inherit(instructionsKnown, knownInstructions);
                }
            }

            if (fork.Configuration is PromptSessionSettings target)
            {
                snapshot.CopyTo(target);

                // A fork that is thrown away has nothing to go on with.
                target.IsTaskFollowUpAllowed &= !temporary;

                if (moving)
                {
                    Generalize(snapshot, target);
                }
            }

            log.Moved(Id, $"forked into session {fork.Id}");

            return fork;
        }
        catch (IOException exception)
        {
            throw new PromptSessionException($"The session could not be branched: {exception.Message}", exception);
        }
        finally
        {
            if (exclusive)
            {
                turn.Release();
            }
        }
    }

    // Gives a branch conversations of its own for the earlier segments too, as it may return to them and write to them.
    private async Task<IReadOnlyList<PromptSegment>> Copies(PromptSessionRecord record, IReadOnlyList<PromptSegment> segments, CancellationToken cancellation = default)
    {
        Dictionary<(PromptProvider, string), PromptBranch> made = [];
        List<PromptSegment> copies = [];

        foreach (PromptSegment segment in segments)
        {
            if (segment.Conversation is not { } conversation)
            {
                copies.Add(segment);
                continue;
            }

            if (!made.TryGetValue((segment.Provider, conversation), out PromptBranch? copy))
            {
                (IPromptEngine held, _, string? key) = EngineOf(segment);
                PromptEngineStart start = Guarded(On(record, held, segment).ToStart(key, null, null));
                copy = await held.Branch(start, null, cancellation);

                // A tool that only branches at the first prompt is made to copy now, so that the branch never writes to the original.
                if (copy.ForkedFrom is not null)
                {
                    copy = await held.Materialize(Guarded((On(record, held, segment) with { AiSessionId = null, ForkedFrom = copy.ForkedFrom, ForkedAt = copy.ForkedAt }).ToStart(key, null, null)), cancellation);
                }

                made[(segment.Provider, conversation)] = copy;
            }

            copies.Add(segment with { AiSessionId = copy.AiSessionId, ForkedFrom = copy.ForkedFrom, ForkedAt = copy.ForkedAt });
        }

        return copies;
    }

    private async Task<TResult> Operate<TResult>(Func<IPromptProcess, CancellationToken, Task<TResult>> operation, CancellationToken cancellation = default, bool isInterruptible = false)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);

        if (!engine.CanPersist)
        {
            throw new NotSupportedException($"{engine.Identifier} cannot do this.");
        }
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token);
        using CancellationTokenSource interruption = new();

        if (isInterruptible)
        {
            lock (gate)
            {
                Interruptible(interruption);
            }
        }

        TResult result = default!;

        try
        {
            using CancellationTokenSource running = CancellationTokenSource.CreateLinkedTokenSource(linked.Token, interruption.Token);

            try
            {
                ObjectDisposedException.ThrowIf(Disposed, this);

                PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
                await Select(snapshot, running.Token);
                Update(record => Merge(record, snapshot));

                PromptSessionRecord effective;

                lock (gate)
                {
                    effective = current;
                }

                ToolEndpoint? endpoint = await Serve(snapshot, running.Token);
                IPromptProcess process = await Open(effective, null, endpoint);

                lock (gate)
                {
                    running.Token.ThrowIfCancellationRequested();
                    active = process;
                }

                try
                {
                    result = await operation(process, running.Token);
                }
                finally
                {
                    active = null;

                    if (running.IsCancellationRequested || TurnForced)
                    {
                        await Release(true);
                    }
                }
            }
            catch (Exception exception) when (IsInterruption(exception, interruption, linked.Token))
            {
            }

            if (isInterruptible && GivenUp is { } failure)
            {
                throw new PromptSessionException(failure);
            }

            if (isInterruptible && TurnInterrupted)
            {
                output.Publish(new PromptInterruptedEvent());
            }

            return result;
        }
        finally
        {
            if (isInterruptible)
            {
                lock (gate)
                {
                    Uninterruptible();
                }

                if (toolServer is { } serving)
                {
                    await serving.Finish();
                }
            }

            turn.Release();
        }
    }

    private IReadOnlyDictionary<string, string> Describe(PromptSessionRecord record)
        => PromptDescriptors.Describe(engine.Identifier, record.Model, record.ModelSettings);

    private void SyncWorkspace(bool isSandboxed)
    {
        if (workspaceStore.IsSandboxed != isSandboxed)
        {
            workspaceStore = new DiskStore(workspaceStore.Folder, isSandboxed);
        }
    }

    private IPromptImageGenerator Generator(PromptImageSetup setup)
    {
        try
        {
            setup.Validate();
        }
        catch (ArgumentException exception)
        {
            throw new PromptSessionException($"The session allows image generation, but the image generation of the environment cannot be used: {exception.Message}", exception);
        }

        return generators(setup);
    }

    private async Task<ToolEndpoint?> Serve(PromptSessionSettingsSnapshot snapshot, CancellationToken cancellation = default)
    {
        PromptTool[] exposed;
        bool hasShell;
        DiskStore workspace;
        PromptTool? images;
        PromptTool? fetch;
        PromptTool? download;
        bool usableTemp;
        PromptTool? search;
        PromptTool? generate;
        PromptTool? delegation;

        lock (gate)
        {
            SyncWorkspace(!snapshot.IsSystemAccessAllowed);
            workspace = workspaceStore;
            hasShell = snapshot.IsShellAllowed;

            if (ownsPool && pool.Settings != snapshot.Storage)
            {
                pool.Settings = snapshot.Storage;
            }

            IStore everything = Files;

            if (hasShell)
            {
                string folder = workspace.Folder;

                if (shellTool is null || shellFolder != folder)
                {
                    shellTool = libraryTools.CreateShell(folder, tasks);
                    shellFolder = folder;
                }
            }

            if (fileToolWorkspace != workspace)
            {
                fileTools = null;
                imageTool = null;
                downloadTool = null;
                generateTool = null;
                fileToolWorkspace = workspace;
            }

            PromptTool[] files = fileTools ??= libraryTools.Create(everything).ToArray();
            images = current.Model?.AcceptsImages != false && engine.Accepts("image/png") ? imageTool ??= libraryTools.CreateImage(everything, GiveImage) : null;
            // The web tools run here, so an AI kept to its workspace, by its sandbox or by where its commands run, gets ones that cannot reach this computer or its network.
            bool confined = (!snapshot.IsShellAllowed && !snapshot.IsSystemAccessAllowed) || starter?.Invoke()?.Confines(workspace.Folder) == true;

            if (webConfined != confined)
            {
                fetchTool = null;
                downloadTool = null;
                webConfined = confined;
            }

            fetch = snapshot.IsWebAllowed ? fetchTool ??= confined ? libraryTools.CreatePublicFetch() : libraryTools.CreateFetch() : null;
            download = snapshot.IsWebAllowed ? downloadTool ??= confined ? libraryTools.CreatePublicDownload(everything, () => settings.Storage.FileLimit) : libraryTools.CreateDownload(everything, () => settings.Storage.FileLimit) : null;
            usableTemp = WorkspaceTempOf().IsUsable;
            PromptImageSetup? imageSetup = snapshot.IsImageGenerationAllowed ? imageSetups() : null;

            if (generateWith != imageSetup)
            {
                generateTool = null;
                generateWith = imageSetup;
                imageGenerator = imageSetup is { } options ? Generator(options) : null;
            }

            generate = imageGenerator is { } generator ? generateTool ??= libraryTools.CreateGenerateImage(everything, generator) : null;
            if (searchWith != snapshot.Search)
            {
                searchTool = null;
                searchWith = snapshot.Search;
            }

            search = snapshot.IsWebAllowed && (snapshot.Search is not null || !engine.NativeSearch) ? searchTool ??= libraryTools.CreateSearch(snapshot.Search) : null;
            timeTool ??= libraryTools.CreateTime();
            toolSearchTool ??= libraryTools.CreateToolSearch(() => servedTools);
            delegation = Delegation(snapshot);
            PromptTool[] following = hasShell || delegation is not null ? taskTools ??= libraryTools.CreateTasks(tasks) : [];
            exposed = files.Concat(hasShell ? [shellTool!] : []).Concat(images is null ? [] : [images]).Concat(fetch is null ? [] : [fetch]).Concat(download is null ? [] : [download]).Concat(search is null ? [] : [search]).Concat(generate is null ? [] : [generate]).Concat([timeTool, toolSearchTool]).Concat(delegation is null ? [] : [delegation]).Concat(following).Concat(snapshot.Tools).Concat(snapshot.Asker is null ? [] : [AskTool()]).Append(RespondTool()).ToArray();

            if (exposed.GroupBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } clash)
            {
                throw new PromptSessionException($"The AI would be offered two tools named '{clash.Key}'.");
            }
        }

        cancellation.ThrowIfCancellationRequested();

        if (toolServer is null || !exposed.SequenceEqual(servedTools))
        {
            await StopTools();
            toolServer = toolHost.Start(exposed);
            servedTools = exposed;
            log.ToolServerStarted(Id, exposed.Length);
        }

        return toolServer.Endpoint with
        {
            HasShell = hasShell,
            SessionName = libraryTools.SessionName,
            CacheName = libraryTools.CacheName,
            WorkspaceTempName = hasShell && usableTemp ? libraryTools.WorkspaceTempName : string.Empty,
            DownloadName = download is not null ? libraryTools.DownloadName : string.Empty,
            FileLimit = snapshot.Storage.FileLimit,
            Retention = snapshot.Storage.Retention
        };
    }

    private PromptTool? Delegation(PromptSessionSettingsSnapshot snapshot)
    {
        turnHelpers = snapshot.Helpers;
        turnDelegation = snapshot.Delegation;
        bool isChoiceRequired = snapshot.Delegation == PromptDelegation.ChoicesOnly;

        if (isHelper || snapshot.Delegation == PromptDelegation.Off || (isChoiceRequired && snapshot.Helpers.Count == 0))
        {
            return null;
        }

        // The tool is made again only when what the AI is shown of it changes, as a new one restarts the AI's process.
        string shape = $"{isChoiceRequired}{string.Concat(snapshot.Helpers.Select(helper => $"\0{helper.Name}\0{helper.Description}"))}";

        if (delegateShape != shape)
        {
            delegateTool = null;
            delegateShape = shape;
        }

        return delegateTool ??= libraryTools.CreateDelegate(Delegate, tasks, snapshot.Helpers, isChoiceRequired);
    }

    private async Task StopTools()
    {
        IPromptToolServer? server = toolServer;
        toolServer = null;
        servedTools = [];

        if (server is not null)
        {
            await server.DisposeAsync();
        }
    }

    private async Task Release(bool immediate)
    {
        IPromptProcess? process = live;
        live = null;

        if (process is null)
        {
            return;
        }

        if (immediate)
        {
            process.Stop();
        }

        await process.DisposeAsync();
    }

    private async Task TearDown()
    {
        lock (gate)
        {
            teardownScheduled = false;
        }

        try
        {
            await turn.WaitAsync();

            try
            {
                if (!engine.CanPersist)
                {
                    await Release(false);
                }
                else if (Stale)
                {
                    await Release(true);
                }
            }
            finally
            {
                turn.Release();
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or Win32Exception or ObjectDisposedException)
        {
        }
    }

    private Task Close(bool immediate)
    {
        Task closed;

        lock (gate)
        {
            if (!disposed)
            {
                disposed = true;
                disposal = Task.Run(() => Finish(immediate), CancellationToken.None);
            }

            closed = disposal!;
        }

        settings.Close();

        if (immediate)
        {
            closing.Cancel();
            live?.Stop();
        }

        return closed;
    }

    private async Task Finish(bool immediate)
    {
        await turn.WaitAsync();

        try
        {
            await Release(immediate);
            lock (gate)
            {
                tasksClosing = true;
            }

            await tasks.DisposeAsync();
            await StopTools();
            await ClosePool();
            await WaitForSaves();
            await SaveConfiguration();
        }
        finally
        {
            turn.Release();
        }

        await pumping.ContinueWith(static _ => { }, CancellationToken.None);

        lock (gate)
        {
            foreach (Pending waiting in pending.Values)
            {
                waiting.Completion.TrySetException(new ObjectDisposedException(nameof(PromptSession)));
            }
        }

        output.Complete();
        await teardown;
    }

    private async Task SaveConfiguration()
    {
        PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
        bool changed;

        lock (gate)
        {
            current = Merge(current, snapshot);
            changed = !current.SameStored(persisted);
        }

        try
        {
            if (changed && await store.Find(current.Id) is not null)
            {
                await Persist();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task ClosePool()
    {
        IStoragePool owned;
        IWorkspaceTemp? ownedTemp;

        lock (gate)
        {
            if (!ownsPool)
            {
                return;
            }

            owned = pool;
            ownedTemp = workspaceTemp;
        }

        ownedTemp?.Dispose();
        await owned.DisposeAsync();
    }

    private IDisposable BeginCommand()
    {
        lock (gate)
        {
            return WorkspaceTempOf().Command();
        }
    }

    private IWorkspaceTemp WorkspaceTempOf()
    {
        if (!ownsPool && workspaceTemp is not null)
        {
            return workspaceTemp;
        }

        if (workspaceTemp is null || workspaceTemp.Folder != Path.Combine(workspaceStore.Folder, libraryTools.WorkspaceTempName))
        {
            workspaceTemp?.Dispose();
            workspaceTemp = new WorkspaceTemp(workspaceStore.Folder, libraryTools.WorkspaceTempName, current.Id.ToString("N"), pool);
        }

        return workspaceTemp;
    }

    // Writes the session's file in the background.
    private void RequestSave()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            saveRequested = true;

            if (!saveRunning)
            {
                saveRunning = true;
                saving = Task.Run(SaveRequested, CancellationToken.None);
            }
        }
    }

    private void OnSettingsChanged()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            RequestSave();

            if (teardownScheduled || live is null)
            {
                return;
            }

            teardownScheduled = true;
            teardown = Task.WhenAll(teardown, Task.Run(TearDown, CancellationToken.None));
        }
    }

    private async Task SaveRequested()
    {
        while (true)
        {
            lock (gate)
            {
                if (!saveRequested || disposed)
                {
                    saveRunning = false;
                    return;
                }

                saveRequested = false;
            }

            try
            {
                await SaveConfiguration();
            }
            catch (PromptSessionException)
            {
            }
        }
    }

    private async Task WaitForSaves()
    {
        Task running;

        lock (gate)
        {
            running = saving;
        }

        await running.ContinueWith(static _ => { }, CancellationToken.None);
    }

    private PromptSessionRecord Merge(PromptSessionRecord record, PromptSessionSettingsSnapshot snapshot)
        => record with { Capability = snapshot.Model.Capability, Effort = snapshot.Effort.Effort ?? PromptEffort.High, ModelChoice = snapshot.Model.Name, ModelVersion = snapshot.Model.Version, EffortLevel = snapshot.Effort.Level, IsShellAllowed = snapshot.IsShellAllowed, IsSystemAccessAllowed = snapshot.IsSystemAccessAllowed, IsWebAllowed = snapshot.IsWebAllowed, IsImageGenerationAllowed = snapshot.IsImageGenerationAllowed, IsTaskFollowUpAllowed = snapshot.IsTaskFollowUpAllowed, Instructions = snapshot.Instructions, Storage = snapshot.Storage, Delegation = snapshot.Delegation, Helpers = snapshot.Helpers, NativeSearch = snapshot.IsWebAllowed && snapshot.Search is null && engine.NativeSearch, McpServers = new Dictionary<string, PromptMcpServer>(snapshot.McpServers) };

    private void Update(Func<PromptSessionRecord, PromptSessionRecord> change)
    {
        lock (gate)
        {
            current = change(current);
        }
    }

    private async Task Persist(CancellationToken cancellation = default)
    {
        PromptSessionLink link;

        PromptSessionRecord saving;

        lock (gate)
        {
            saving = current;
            link = saving.ToLink();
        }

        await store.Save(link, cancellation);

        lock (gate)
        {
            persisted = saving;
        }
    }

    // A folder an AI writes while confined must not configure the tool that runs on this computer.
    private PromptEngineStart Guarded(PromptEngineStart start) => start with { IsUntrusted = starter?.Invoke()?.Confines(start.WorkingFolder) == true };

    private async Task PersistConfiguration(CancellationToken cancellation)
    {
        bool changed;

        lock (gate)
        {
            changed = !current.SameStored(persisted);
        }

        if (changed)
        {
            await Persist(cancellation);
        }
    }

    private async Task Select(PromptSessionSettingsSnapshot snapshot, CancellationToken cancellation)
    {
        PromptModelRequest request = new() { Model = snapshot.Model, Effort = snapshot.Effort };

        lock (gate)
        {
            // The latest version of a model asked for by name can move while the session is open, so that choice is made again now and then.
            if (selected is { } made && made.Request == request && (request.Model.Name is null || Time.GetUtcNow() - made.Time < selectionLifetime))
            {
                return;
            }
        }

        PromptModelSelection selection = await service.Select(request, apiKey, cancellation);
        IReadOnlyDictionary<string, string> changed;
        bool different;
        List<string> notes;

        lock (gate)
        {
            selected = (request, Time.GetUtcNow());
            notes = [.. selection.Notes.Except(said)];
            said = selection.Notes;

            if (selection.Latest is { } name && selection.LatestVersion is { } version)
            {
                if (current.RanModel == name && current.RanVersion is { } before && version.CompareVersion(before) > 0)
                {
                    notes.Add($"{selection.LatestName} now runs version {version}, up from {before}.");
                }

                current = current with { RanModel = name, RanVersion = version };
            }

            current = current with { Model = selection.Model, ModelSettings = selection.Settings };
            changed = Describe(current);
            different = !changed.OrderBy(entry => entry.Key, StringComparer.Ordinal).SequenceEqual(descriptors.OrderBy(entry => entry.Key, StringComparer.Ordinal));
            descriptors = changed;
        }

        foreach (string note in notes)
        {
            output.Publish(new PromptNoticeEvent { Text = note, IsModelChange = true });
        }

        if (different)
        {
            output.Publish(new PromptDescriptorsEvent { Descriptors = changed });
        }

        log.ModelChanged(Id, $"{engine.Identifier} runs {selection.Model.Id} for {request.Model} and {request.Effort}");
    }

    private sealed record Queued(string Text, IReadOnlyList<PromptAttachment> Attachments, string? Request, IReadOnlyList<string> Notes);

    private sealed record Unread(string Id, IReadOnlyList<Queued> Items, string[] Told, bool FromTool);

    private sealed record RespondInput([property: JsonPropertyName("request_id")] string RequestId, JsonElement Answer);

    private sealed class Pending(JsonElement? schema)
    {
        public JsonElement? Schema { get; } = schema;

        public TaskCompletionSource<string> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed record TurnStart(PromptSessionRecord Record, string? Schema, ToolEndpoint? Endpoint, bool Persistent, IReadOnlyList<string> Notes, int Told, string? Handover);
}
