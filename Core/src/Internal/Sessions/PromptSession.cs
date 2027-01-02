namespace Markwardt.LiveAi;

/// <inheritdoc />
internal sealed class PromptSession : IPromptSession, IPromptExecutor
{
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
    /// <param name="environment">The environment the session runs in until it is closed, or <see langword="null" /> for an empty one.</param>
    /// <param name="hold">The lock of the session, which is let go when the session has been closed completely, or <see langword="null" /> for none.</param>
    /// <param name="folders">The folders the application chose for the session, or <see langword="null" /> for none.</param>
    public PromptSession(PromptSessionRecord record, string? apiKey, IPromptSessionStore store, IPromptToolService service, IPromptEngine engine, ITurnRunner runner, IPromptToolHost toolHost, IPromptLibraryTools libraryTools, IPromptSessionOpener opener, ILogger? logger = null, TimeProvider? time = null, Func<PromptImageSetup, IPromptImageGenerator>? generators = null, PromptEnvironment? environment = null, IPromptSessionLock? hold = null, PromptSessionFolders? folders = null)
    {
        Id = record.Id.ToString("N");
        Time = time ?? TimeProvider.System;
        this.store = store;
        this.runner = runner;
        this.opener = opener;
        this.environment = environment ?? new();
        Func<IToolProcessStarter?> starter = () => this.environment.ToolProcesses;
        this.hold = hold;
        log = new PromptLog(logger);
        output = new(exception => log.WatcherFailed(Id, exception));
        requester = new PromptRequester(this, closing.Token);
        unfinished = record.Unfinished;
        settings = new PromptSessionSettings(record, [.. libraryTools.GetReservedNames(), answers.Tool.Name]);
        // Whatever still ran when the session was last closed can no longer be followed.
        PromptSessionRecord current = record with { Tasks = [.. record.Tasks.Select(task => task.State == PromptStoredTaskState.Running ? task with { State = PromptStoredTaskState.Lost } : task)] };
        links = new PromptLinkWriter(record, current, store, settings.Snapshot, message => log.StorageProblem(Id, message));
        route = new PromptProviderRoute(new PromptRoute(engine, service, apiKey, record.Setup.AccountFolder), Time);
        model = Describe(record);
        this.folders = folders;
        folderRules = new PromptFolderRules(store.DataFolder);
        settings.UseFolders(folders);
        files = new PromptSessionFiles(record.WorkingFolder, new StoragePool(Time, record.Storage, store.GetStorageFolder(record.Id), message => log.StorageProblem(Id, message), folders?.SessionStorage), libraryTools.SessionName, libraryTools.TempName, (workspace, temp) => this.environment.FileToolCommand is { } command ? new FileProgram(workspace, command, starter, this.environment.CommandVariables, temp) : null, folders?.Temp);
        Workspace = new CurrentStore(() => Files);
        storageName = libraryTools.SessionName;
        historyDue = record.Earlier.Count > 0;
        calls = new PromptToolCalls(Time, Shown);
        tasks = new PromptTasks(Time, files.BeginCommand, starter, record.Tasks.Select(task => int.TryParse(task.Id.AsSpan(task.Id.IndexOf('-') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0).DefaultIfEmpty().Max(), calls.BeginTask, this.environment.CommandVariables);
        PromptToolHandlers handlers = new() { Respond = answers.Tool, Ask = Ask, Delegate = Delegate, Helpers = () => settings.Helpers, FileLimit = () => settings.Storage.FileLimit, Place = () => Place };
        tools = new PromptToolSet(toolHost, libraryTools, tasks, handlers, calls, count => log.ToolServerStarted(Id, count), generators ?? (setup => setup.CreateGenerator()), () => this.environment.ImageGeneration, starter);
        inputs = new PromptInputQueue(answers, OnStateEntered, taken => log.Steered(Id, taken), TaskResults, Work, SaveImages);
        idle = new IdleClock(Time, () => settings.IdleRelease, Tidy);
        settings.Changed += OnSettingsChanged;
        tasks.Started += OnTaskStarted;
        tasks.Ended += OnTaskEnded;
    }

    private readonly string delegatedNote = "A task was delegated to you by another AI that is working with the user and cannot see your work. Do it, and answer with the result only: what you found or did, in a form the other AI can use as it is.";

    private readonly string sharedNote = "A task was delegated to you by another AI that is working with the user, and you continue its conversation as it stood before its current request. Do the task, and answer with the result only: what you found or did, in a form the other AI can use as it is.";

    private readonly string followUpText = "This message was sent because a background task of yours ended without you hearing of it. The user did not type it.";

    private readonly string resumedNote = "The application ended while you were working on this input, which is given to you again. Go on with it from where you stopped: see first what is done already, and do not do it twice.";

    private readonly int corrections = 2;

    private readonly TimeSpan interruptDeadline = TimeSpan.FromSeconds(10);

    private readonly TimeSpan stopGrace = TimeSpan.FromSeconds(2);

    private readonly TimeSpan retryLimit = TimeSpan.FromMinutes(10);

    private readonly TimeSpan noteInterval = TimeSpan.FromHours(1);

    private readonly IPromptSessionStore store;

    private readonly ITurnRunner runner;

    private readonly IPromptSessionOpener opener;

    private readonly PromptSessionFolders? folders;

    private readonly IPromptFolderRules folderRules;

    private readonly PromptEnvironment environment;

    private readonly IPromptSessionLock? hold;

    private readonly IPromptLog log;

    private readonly PromptSessionSettings settings;

    private readonly IPromptLinkWriter links;

    private readonly IPromptProviderRoute route;

    private readonly IPromptSessionFiles files;

    private readonly IPromptToolCalls calls;

    private readonly IPromptToolSet tools;

    private readonly IPromptImageAttachments imageAttachments = new PromptImageAttachments();

    private readonly IProviderDefinition.IFactory definitions = new IProviderDefinition.Factory();

    private readonly IPromptAnswers answers = new PromptAnswers();

    private readonly IPromptInputQueue inputs;

    private readonly IPromptTasks tasks;

    private readonly IPromptRequester requester;

    private readonly IPromptChain chain = new PromptChain();

    private readonly IPromptHandover handover = new PromptHandover();

    private readonly IPromptSchema schemas = new PromptSchema();

    private readonly Broadcast<PromptEvent> output;

    private readonly IPending forks = new Pending();

    private readonly IPending helpers = new Pending();

    private readonly IIdleClock idle;

    private readonly string storageName;

    private readonly SemaphoreSlim turn = new(1, 1);

    private readonly SemaphoreSlim delegating = new(3, 3);

    private readonly CancellationTokenSource closing = new();

    private readonly object gate = new();

    private volatile bool tasksClosing;

    private volatile bool isHelper;

    // Helpers and one-off requests make no reports of their own.
    private readonly PromptSessionOptions unassisted = new() { StatusInterval = Timeout.InfiniteTimeSpan, IsReceiptConfirmed = false };

    private readonly string statusNote = "A status update is due. Say in a sentence or two what you have done and what comes next, then carry on with your work. This is not a new request and needs no other reply.";

    private volatile bool isReading;

    private volatile bool hasWritten;

    private bool historyDue;

    // The history is written with and without a turn, and an older one is not to be written over a newer one.
    private readonly SemaphoreSlim writingHistory = new(1, 1);

    private string? turnText;

    private DateTimeOffset? turnStarted;

    private DateTimeOffset? lastPrompted;

    private (string Id, Action<PromptEvent>? Aside)? turnWork;

    private IPromptPlace? turnPlace;

    // Whether the work that runs reports the details, which its tool was started for.
    private bool? isDetailed;

    private readonly IPromptServerStates servers = new PromptServerStates();

    private CancellationTokenSource? turnInterrupt;

    private bool turnInterrupted;

    // The interruption of work that waits for the conversation.
    private CancellationTokenSource? entering;

    private int stops;

    // Is cancelled when everything is stopped, for what does not hold the conversation.
    private CancellationTokenSource stopping = new();

    private PromptUnfinishedWork? unfinished;

    private TaskCompletionSource turnEnded = new();

    private bool turnForced;

    private PromptFailure? turnFailure;

    private PromptRunning? model;

    private PromptUsage usage = new();

    private (bool IsKnown, string? Text) instructions;

    private volatile IPromptProcess? live;

    private volatile IPromptProcess? active;

    private PromptSessionRecord? spawnedFrom;

    private string? spawnedSchema;

    private ToolEndpoint? spawnedTools;

    private Task teardown = Task.CompletedTask;

    private bool teardownScheduled;

    private bool finishing;

    private bool disposed;

    private Task? disposal;

    /// <inheritdoc />
    public TimeProvider Time { get; }

    /// <inheritdoc />
    public string WorkspacePath => links.Current.WorkingFolder;

    /// <inheritdoc />
    public IStore Workspace { get; }

    /// <summary>
    /// Gets the store the AI's file tools work on: the workspace, if there is one, with the session storage and the temporary folder of the session at their places in the top level.
    /// </summary>
    internal IStore Files => files.View(!settings.IsSystemAccessAllowed, !settings.IsWorkspaceWriteAllowed).Files;

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public PromptProvider Provider => Engine.Provider;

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
    public PromptRunning? Model
    {
        get
        {
            lock (gate)
            {
                return model;
            }
        }
    }

    /// <inheritdoc />
    public PromptUnfinishedWork? Unfinished
    {
        get
        {
            lock (gate)
            {
                return unfinished;
            }
        }
    }

    /// <inheritdoc />
    public PromptSessionState State => inputs.State;

    private IPromptEngine Engine => route.Current.Engine;

    // A helper and a request in a fork work in the storage of the session, which may have a history of its own there.
    private string HistoryName => files.IsBorrowed ? $"history-{Id}.md" : "history.md";

    private bool Stale
    {
        get
        {
            PromptSessionRecord wanted = settings.Snapshot().ApplyTo(links.Current);

            lock (gate)
            {
                return spawnedFrom is { } started && !started.SameProcess(wanted);
            }
        }
    }

    private IPromptPlace? Place
    {
        get
        {
            lock (gate)
            {
                return turnPlace;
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

    // Whether nothing new is taken, though what was asked before may still run.
    private bool Closing
    {
        get
        {
            lock (gate)
            {
                return disposed || finishing;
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

    /// <inheritdoc />
    public void Apply(PromptSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        settings.Apply(options);
    }

    /// <inheritdoc />
    public Task Delivered(CancellationToken cancellation = default)
        => output.Delivered(cancellation);

    /// <inheritdoc />
    public IDisposable Watch(Action<PromptEvent> watcher)
        => output.Watch(watcher);

    /// <inheritdoc />
    public IAsyncEnumerable<PromptEvent> Events(CancellationToken cancellation = default)
        => output.Events(cancellation);

    /// <inheritdoc />
    public IPromptWork Start(string input, PromptRequestOptions? options = null)
        => requester.Start(input, options ?? new());

    /// <inheritdoc />
    public async Task<string> Request(string input, PromptRequestOptions? options = null, CancellationToken cancellation = default)
    {
        try
        {
            return await requester.Request(input, options ?? new(), cancellation);
        }
        finally
        {
            await output.Delivered(cancellation);
        }
    }

    /// <inheritdoc />
    public IPromptWork Continue(PromptRequestOptions? options = null)
    {
        PromptException.ThrowIfClosed(Closing);
        PromptUnfinishedWork cut = Unfinished ?? throw new PromptException(PromptFailureKind.WrongState, "The session has no work that was cut off.", "nothing_unfinished");
        PromptRequestOptions given = options ?? new();
        return Start(cut.Input, given with { Notes = [resumedNote, .. given.Notes] });
    }

    /// <inheritdoc />
    public IAsyncEnumerable<PromptEvent> Execute(PromptRun run, CancellationToken cancellation = default)
        => run.Mode switch
        {
            PromptRequestMode.Direct => Direct(run, cancellation),
            PromptRequestMode.Queued => Queued(run, cancellation),
            PromptRequestMode.Mixed => Mixed(run, cancellation),
            PromptRequestMode.Fork => Forked(run, cancellation),
            _ => throw new ArgumentOutOfRangeException(nameof(run))
        };

    /// <inheritdoc />
    public async Task Send(string input, PromptSendOptions? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        foreach (string note in options?.Notes ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(note);
        }

        IReadOnlyList<PromptAttachment> attachments = options?.Attachments ?? [];
        _ = attachments.Prepare(input, Engine);
        cancellation.ThrowIfCancellationRequested();
        await inputs.Deliver(new PromptQueuedInput(input, attachments, null, options?.Notes ?? []) { Model = options?.Model, Effort = options?.Effort }, cancellation).Reported(closing.Token, cancellation);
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
        PromptException.ThrowIfClosed(Disposed);

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        using CancellationTokenSource interruption = new();

        if (!await Enter(interruption, linked.Token))
        {
            yield return new PromptInterruptedEvent();
            yield break;
        }

        lock (gate)
        {
            turnStarted = Time.GetUtcNow();
            turnWork = (run.Id, run.Aside);
        }

        Note(Time.GetUtcNow(), noteInterval);
        bool succeeded = false;

        try
        {
            PromptException.ThrowIfClosed(Disposed);

            // Only now, since the session may have moved to a provider that takes other files while this waited.
            (string prompt, IReadOnlyList<PromptAttachment> binary) = run.Attachments.Prepare(run.Text, Engine);

            lock (gate)
            {
                turnText = prompt;
            }

            using CancellationTokenSource running = CancellationTokenSource.CreateLinkedTokenSource(linked.Token, interruption.Token);

            // Before anything is waited for, so that prompts come in the order they were started. Disposed before the calls of the tools are waited for, one of which may be waiting to have it back.
            using IPromptPlace? place = AskPlace();
            await Note(new PromptUnfinishedWork { Input = run.Text, Started = Time.GetUtcNow() }, linked.Token);
            bool isReady = await Ready(place, interruption, running.Token, linked.Token);
            using IPromptRetryBudget budget = Budget(interruption);
            TurnStart? start = isReady ? await Begin(run, running.Token, linked.Token) : null;
            bool interrupted = start is null;

            lock (gate)
            {
                isDetailed = start?.Record.IsDetailReported;
            }

            if (start is not null)
            {
                using ITimer? reminding = Remind(start.Record.StatusInterval);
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
                    // What is streamed of a message that is not complete, which some tools leave at that when they are stopped.
                    IPromptDraft draft = new PromptDraft();

                    await using (IAsyncEnumerator<PromptEngineEvent> events = Run(start, asked, attached, running.Token).GetAsyncEnumerator(running.Token))
                    {
                        while (true)
                        {
                            ExceptionDispatchInfo? broken = null;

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
                            catch (Exception exception) when ((held ?? draft.Text) is not null)
                            {
                                broken = ExceptionDispatchInfo.Capture(exception);
                            }

                            if (broken is not null)
                            {
                                foreach (string left in new[] { held, draft.Text }.OfType<string>())
                                {
                                    yield return new PromptMessageEvent { Text = left };
                                }

                                broken.Throw();
                            }

                            PromptEngineEvent output = events.Current;

                            if (output.Kind == PromptEngineEventKind.Read)
                            {
                                inputs.Recorded(output.Text);
                            }

                            if (!delivered && output.Kind is not (PromptEngineEventKind.Failed or PromptEngineEventKind.Read) && output.Event is not (PromptWindowsEvent or PromptRetryEvent or PromptModelChangedEvent or PromptServerEvent))
                            {
                                delivered = true;
                                Delivered(start);
                            }

                            // The handover has arrived when the AI shows that it works on the prompt it was in.
                            if (handing && (output.Kind is PromptEngineEventKind.Reply or PromptEngineEventKind.Working || output.Event is PromptDeltaEvent or PromptThinkingEvent or PromptToolCallEvent))
                            {
                                handing = false;
                                await Received(start.Record.Handover!, linked.Token);
                            }

                            if (output.Kind == PromptEngineEventKind.Failed && TurnInterrupted)
                            {
                                continue;
                            }

                            // The time until a note counts from the last the AI said.
                            if (start.Record.StatusInterval is { } quiet && (output.Kind == PromptEngineEventKind.Reply || output.Event is PromptDeltaEvent))
                            {
                                reminding?.Change(quiet, quiet);
                            }

                            if (output.Kind == PromptEngineEventKind.Reply)
                            {
                                draft.Complete();
                            }
                            else if (output.Event is { } happened)
                            {
                                draft.Take(happened);
                            }

                            if (held is not null && (output.Kind is PromptEngineEventKind.Reply or PromptEngineEventKind.Failed || output.Event is PromptToolCallEvent or PromptToolResultEvent))
                            {
                                yield return new PromptMessageEvent { Text = held };
                                held = null;
                            }

                            if (output.Kind == PromptEngineEventKind.Failed)
                            {
                                if (draft.Text is { } cut)
                                {
                                    yield return new PromptMessageEvent { Text = cut };
                                }

                                throw new PromptException(output.Cause);
                            }

                            Watch(output, budget, interruption);

                            if (output.Kind == PromptEngineEventKind.Session)
                            {
                                await Link(output.Text, linked.Token);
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

                                if (IsReported(output.Event!) && (output.Event is not PromptServerEvent server || servers.Take(start.Record.McpServers, server)))
                                {
                                    yield return output.Event is PromptToolCallEvent call ? call.Unified() : output.Event!;
                                }

                                calls.Report(output.Event);
                            }
                        }
                    }

                    if (run.Schema is not { } wanted || interrupted || TurnInterrupted || GivenUp is not null)
                    {
                        if (held is not null)
                        {
                            yield return new PromptMessageEvent { Text = held };
                        }

                        if (draft.Text is { } cut && (interrupted || TurnInterrupted || GivenUp is not null))
                        {
                            yield return new PromptMessageEvent { Text = cut };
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
                        throw PromptException.BadOutput(answer is null ? "The AI wrote no structured output." : $"The AI's structured output does not follow the schema:\n{problem}", answer);
                    }

                    asked = isPrompted ? $"{Correction(problem)}\n\n{Asked(wanted)}" : Correction(problem);
                    attached = [];

                    // The conversation has begun by now, so a process that has to be started again resumes it, still with the settings the work began with.
                    PromptSessionRecord latest = links.Current;
                    start = start with { Record = start.Record with { AiSessionId = latest.AiSessionId, ForkedFrom = latest.ForkedFrom, ForkedAt = latest.ForkedAt }, Notes = delivered ? [] : start.Notes };
                }
            }

            if (GivenUp is { } failure)
            {
                throw new PromptException(failure);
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
                turnWork = null;
                lastPrompted = Time.GetUtcNow();
                turnPlace = null;
                isDetailed = null;
            }

            inputs.EndWork();

            try
            {
                await tools.Finish();
                calls.Clear();

                // Work that the end of the session cut off stays noted, for the next load to tell of.
                if (succeeded || !closing.IsCancellationRequested)
                {
                    await Note(null);
                }
            }
            finally
            {
                idle.Touch();
                turn.Release();
            }
        }
    }

    // Takes the conversation for work that can be interrupted, and gives false when it was interrupted before.
    private async Task<bool> Enter(CancellationTokenSource interruption, CancellationToken cancellation)
    {
        bool isStopped;

        lock (gate)
        {
            entering = interruption;
            isStopped = stops > 0;
        }

        try
        {
            if (isStopped)
            {
                return false;
            }

            return await Hold(interruption, interruption.Token, cancellation);
        }
        finally
        {
            lock (gate)
            {
                entering = entering == interruption ? null : entering;
            }
        }
    }

    // Waits for the conversation, unless it is given up before, which gives false.
    private async Task<bool> Hold(CancellationTokenSource interruption, CancellationToken abandoned, CancellationToken cancellation)
    {
        using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation, abandoned);

        try
        {
            await turn.WaitAsync(waiting.Token);
        }
        catch (OperationCanceledException) when (abandoned.IsCancellationRequested && !cancellation.IsCancellationRequested)
        {
            return false;
        }

        lock (gate)
        {
            if (!abandoned.IsCancellationRequested)
            {
                Interruptible(interruption);
                return true;
            }
        }

        turn.Release();
        return false;
    }

    // Asks for a place on the server the session runs on, if that has only so many.
    private IPromptPlace? AskPlace()
    {
        IPromptPlace? place = route.Current.Service.Places?.Enter(ahead => Publish(new PromptWaitingEvent { Ahead = ahead }));

        lock (gate)
        {
            turnPlace = place;
        }

        return place;
    }

    // Waits for the place, and gives false when the work was interrupted before it had it.
    private async Task<bool> Ready(IPromptPlace? place, CancellationTokenSource interruption, CancellationToken running, CancellationToken cancellation)
    {
        try
        {
            await (place?.Ready ?? Task.CompletedTask).WaitAsync(running);
            return true;
        }
        catch (OperationCanceledException exception) when (IsInterruption(exception, interruption, cancellation))
        {
            return false;
        }
    }

    // Stores what the session works on, or that it has ended it, which a session that is thrown away has no use for.
    private async Task Note(PromptUnfinishedWork? work, CancellationToken cancellation = default)
    {
        if (!links.Current.IsTemporary)
        {
            links.Update(record => record with { Unfinished = work });

            lock (gate)
            {
                unfinished = null;
            }

            await links.Write(cancellation);
        }
    }

    // Notes when a prompt ran, for the next write of the link. While the session is open that is not worth a write for each prompt.
    private void Note(DateTimeOffset moment, TimeSpan interval)
        => links.Update(record => moment - record.LastPrompted < interval ? record : record with { LastPrompted = moment });

    // Notes the conversation the tool reports, which is another one after a branch or a compaction.
    private async Task Link(string conversation, CancellationToken cancellation = default)
    {
        if (conversation != links.Current.AiSessionId)
        {
            links.Update(record => record with { AiSessionId = conversation, ForkedFrom = null, ForkedAt = null });
            await links.Write(cancellation);
        }
    }

    /// <inheritdoc />
    public Task<bool> Interrupt(CancellationToken cancellation = default)
        => StopTurn(cancellation).Reported(closing.Token, cancellation);

    private async Task<bool> StopTurn(CancellationToken cancellation = default, TimeSpan? deadline = null)
    {
        CancellationTokenSource? source;
        IPromptProcess? process;
        Task ended;
        bool first;

        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed);
            source = turnInterrupt;

            if (source is null)
            {
                if (entering is null)
                {
                    return false;
                }

                // Nothing was begun that would have to be told.
                _ = entering.CancelAsync();
                return true;
            }

            first = !turnInterrupted;
            turnInterrupted = true;
            process = active;
            ended = turnEnded.Task;
        }

        IReadOnlyList<(string Id, string Description)> stopped = tasks.StopAll();
        tasks.Mute();
        Remember(stopped);
        bool halted = await Halt(source, process, ended, first ? deadline ?? interruptDeadline : deadline, cancellation);
        bool over;

        lock (gate)
        {
            over = turnInterrupt is null || turnInterrupt == source;
        }

        // The AI may have started another one before its tool was stopped.
        if (over)
        {
            Remember(tasks.StopAll());
        }

        return halted;
    }

    /// <inheritdoc />
    public Task Stop(TimeSpan? deadline = null, CancellationToken cancellation = default)
    {
        ToolCallScope.Waits();
        return Told(StopAll(deadline, cancellation), cancellation);
    }

    private async Task StopAll(TimeSpan? deadline, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(deadline ?? TimeSpan.Zero, TimeSpan.Zero, nameof(deadline));
        CancellationTokenSource stopped;
        Task ended;

        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed);

            // Work that was taken on and does not have the conversation yet sees this when it asks for it.
            stops++;
            stopped = stopping;
            stopping = new();
            _ = entering?.CancelAsync();
            ended = turnInterrupt is null ? Task.CompletedTask : turnEnded.Task;
        }

        try
        {
            inputs.Halt();
            await stopped.CancelAsync();
            Remember(tasks.StopAll());
            tasks.Mute();
            await StopTurn(cancellation, deadline ?? interruptDeadline);
            await ended.WaitAsync(cancellation);
            await inputs.Idle(cancellation);
            await forks.Ended(cancellation);
            Remember(tasks.StopAll());
            await tasks.Clear().WaitAsync(cancellation);
            tasks.Mute();
        }
        finally
        {
            lock (gate)
            {
                stops--;
            }

            inputs.Resume();
        }
    }

    private IPromptRetryBudget Budget(CancellationTokenSource source)
        => new PromptRetryBudget(Time, retryLimit, Engine.TimesRetriesFromLatest, failure => GiveUp(source, failure));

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
        else if (happened.Kind is PromptEngineEventKind.Reply or PromptEngineEventKind.Working || happened.Event is PromptDeltaEvent or PromptThinkingEvent or PromptToolCallEvent or PromptToolResultEvent or PromptNoticeEvent)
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
            links.Update(record => record with { EndedBecause = failure.Message });
        }

        links.Request();

        _ = Halt(source, process, ended, interruptDeadline).ContinueWith(static task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    // Without a deadline the one of an earlier call holds.
    private async Task<bool> Halt(CancellationTokenSource source, IPromptProcess? process, Task ended, TimeSpan? deadline, CancellationToken cancellation = default)
    {
        try
        {
            // A process that was not given the work yet cannot be asked to stop it.
            if (process is { IsRunning: true })
            {
                if (deadline is { } limit)
                {
                    _ = Enforce(source, process, ended, limit);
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
        catch (Exception exception) when (exception is OperationCanceledException or PromptException or IOException && !cancellation.IsCancellationRequested && (ended.IsCompleted || TurnForced))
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
                    tools.Interrupt();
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
    /// <param name="deadline">How long the process has to stop by itself.</param>
    /// <returns>A task that completes when the work has ended or was cancelled.</returns>
    private async Task Enforce(CancellationTokenSource source, IPromptProcess process, Task ended, TimeSpan deadline)
    {
        if (await EndsWithin(ended, deadline))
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
        => !cancellation.IsCancellationRequested && (exception is OperationCanceledException ? interruption.IsCancellationRequested || TurnForced : exception is PromptException or IOException && TurnForced);

    /// <inheritdoc />
    public IDisposable GrantReadAccess(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        PromptException.ThrowIfClosed(Disposed);

        string full = Path.GetFullPath(folder);
        return Directory.Exists(full) ? files.Grant(new DiskStore(full, false).Resolve(string.Empty)) : throw new PromptException(PromptFailureKind.NotFound, $"The folder '{folder}' does not exist.", "folder_missing");
    }

    /// <inheritdoc />
    public Task<IPromptSession> Fork(PromptForkOptions? options = null, CancellationToken cancellation = default)
        => Waited(() => Split(options ?? new(), cancellation)).Reported(closing.Token, cancellation);

    // For what waits for the conversation: a tool that asks for it waits for the work that holds it.
    private Task<TResult> Waited<TResult>(Func<Task<TResult>> work)
    {
        ToolCallScope.Waits();
        return work();
    }

    private async Task<IPromptSession> Split(PromptForkOptions options, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(Closing);
        string? workspace = Workspaced(options.WorkspacePath);
        PromptSessionFolders? own = folderRules.Check(options.TempFolder, options.SessionStorageFolder, [.. new[] { links.Current.WorkingFolder, workspace, folders?.Temp, folders?.SessionStorage }.OfType<string>()]);
        using IDisposable pending = forks.Begin();
        DateTimeOffset started;

        lock (gate)
        {
            started = turnStarted ?? Time.GetUtcNow();
        }

        IPromptSession fork = await Branch(options.At, cancellation, !options.SkipRunning, before: options.SkipRunning ? started : null, own: own);

        if (workspace is null)
        {
            return fork;
        }

        PromptSession made = Own(fork);

        try
        {
            await made.Relocate(workspace, cancellation);
            return fork;
        }
        catch
        {
            made.Abandon();
            await Discard(made, made.route.Current.Service);
            throw;
        }
    }

    // The full path of a workspace folder that was given, which has to be there.
    private string? Workspaced(string? path)
    {
        string? workspace = path is null ? null : Path.GetFullPath(path);
        return workspace is null || Directory.Exists(workspace) ? workspace : throw PromptException.NoWorkspace(path);
    }

    /// <inheritdoc />
    public Task Rewind(PromptHistoryPoint to, CancellationToken cancellation = default)
        => Told(Return(to, cancellation), cancellation);

    // Reports the errors of work, and returns when the watchers have been told of what it did.
    private async Task Told(Task work, CancellationToken cancellation = default)
    {
        try
        {
            await work.Reported(closing.Token, cancellation);
        }
        finally
        {
            await output.Delivered(cancellation);
        }
    }

    private async Task Return(PromptHistoryPoint to, CancellationToken cancellation = default)
    {
        ToolCallScope.Waits();
        PromptException.ThrowIfClosed(Closing);

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token);

        try
        {
            PromptException.ThrowIfClosed(Disposed);

            (_, PromptSessionRecord source, PromptRoute now) = Situation();
            IReadOnlyList<PromptSegment> segments = source.ToLink().Segments;
            PromptSegment segment = to.Part >= 0 && to.Part < segments.Count ? segments[to.Part] : throw new PromptException(PromptFailureKind.NotFound, "The session has no conversation at that entry.", "point_missing");

            if (segment.Conversation is null)
            {
                throw new PromptException(PromptFailureKind.NotFound, "The session has no conversation to rewind.", "point_missing");
            }

            PromptRoute held = now.Of(segment);
            PromptSessionRecord target = source.On(held.Engine, segment) with
            {
                Earlier = [.. segments.Take(to.Part)],
                Retired = [.. source.Retired, .. segments.Skip(to.Part).Where(dropped => dropped.AiSessionId is not null)]
            };
            await CheckPoint(held.Engine, segment, to, source.IsMoved, null, linked.Token);
            PromptBranch branch = await held.Engine.Branch(Start(target, held), to with { Part = 0 }, linked.Token);
            branch = await Own(held, target, branch, linked.Token);
            target = target with { AiSessionId = branch.AiSessionId, ForkedFrom = branch.ForkedFrom, ForkedAt = branch.ForkedAt };

            if (held != now || to.Part < segments.Count - 1)
            {
                await Adopt(target, held, linked.Token);
            }
            else
            {
                await links.Replace(target, null, linked.Token);
                links.Request();
            }

            lock (gate)
            {
                // The note that told of the latest instructions may be among what was taken back.
                instructions = default;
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
    public Task Move(string? workspacePath, CancellationToken cancellation = default)
        => Relocate(workspacePath, cancellation).Reported(closing.Token, cancellation);

    private async Task Relocate(string? workspacePath, CancellationToken cancellation = default)
    {
        ToolCallScope.Waits();
        PromptException.ThrowIfClosed(Closing);
        string? workspace = Workspaced(workspacePath);

        if (folders is not null && workspace is not null)
        {
            folderRules.CheckWorkspace(folders, workspace);
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token);

        try
        {
            PromptException.ThrowIfClosed(Disposed);

            string folder = workspace ?? store.GetWorkspaceFolder(links.Current.Id);
            bool made = !Directory.Exists(folder);
            Directory.CreateDirectory(folder);

            PromptSessionRecord source = links.Current;

            try
            {
                IReadOnlyList<PromptSegment> segments = source.ToLink().Segments;

                foreach (PromptSegment segment in segments.Where(segment => segment.Conversation is not null).DistinctBy(segment => (segment.Provider, segment.Conversation)))
                {
                    IPromptEngine held = route.Current.EngineOf(segment);

                    // An earlier conversation that the tool has lost must not keep the session from being moved.
                    if (segment == segments[^1] || held.HasSession(segment.Conversation!))
                    {
                        await held.MoveSession(segment.Conversation!, folder, linked.Token);
                    }
                }

                await links.Replace(source with { WorkingFolder = folder, WorkspacePath = workspace }, () => files.Enter(folder), linked.Token);
                links.Request();
            }
            catch
            {
                if (made)
                {
                    RemoveFolder(folder);
                }

                throw;
            }

            await Release(true);
            log.Moved(Id, "moved to another workspace");

            if (source.WorkspacePath is null && workspace is not null && source.WorkingFolder != folder)
            {
                RemoveFolder(source.WorkingFolder);
            }
        }
        finally
        {
            turn.Release();
        }
    }

    private void RemoveFolder(string folder)
    {
        try
        {
            new DirectoryInfo(folder).Remove();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.StorageProblem(Id, $"The folder '{folder}' could not be removed completely: {exception.Message}");
        }
    }

    /// <inheritdoc />
    public Task Compact(CancellationToken cancellation = default)
        => Told(Operate(async (process, token) =>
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

                    throw new PromptException(output.Cause);
                }

                Watch(output, budget, source!);

                if (output.Event is PromptRetryEvent or PromptModelChangedEvent || (output.Event is PromptServerEvent server && servers.Take(settings.Snapshot().McpServers, server)))
                {
                    Publish(output.Event);
                }

                if (output.Kind == PromptEngineEventKind.Session)
                {
                    await Link(output.Text, cancellation);
                }
            }

            return true;
        }, cancellation, true), cancellation);

    /// <inheritdoc />
    public Task<PromptContext> GetContext(CancellationToken cancellation = default)
        => Operate((process, token) => process.GetContext(token), cancellation).Reported(closing.Token, cancellation);

    /// <inheritdoc />
    public IAsyncEnumerable<PromptHistoryEntry> GetHistory(PromptHistoryPoint? before = null, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(Disposed);
        return ReadHistory(before, cancellation);
    }

    private async IAsyncEnumerable<PromptHistoryEntry> ReadHistory(PromptHistoryPoint? before, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        (PromptSessionRecord record, PromptRoute now) = links.Read(record => (record, route.Current));

        await foreach (PromptHistoryEntry entry in ReadSegments(record, now, 0, before, cancellation))
        {
            yield return entry.Event is PromptToolCallEvent call ? entry with { Event = call.Unified() } : entry;
        }
    }

    // The entries of the segments from one place on and before a point, newest first.
    private async IAsyncEnumerable<PromptHistoryEntry> ReadSegments(PromptSessionRecord record, PromptRoute now, int from, PromptHistoryPoint? before, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        IReadOnlyList<PromptSegment> segments = record.ToLink().Segments;

        for (int part = Math.Min(segments.Count - 1, before?.Part ?? int.MaxValue); part >= from; part--)
        {
            if (segments[part].Conversation is null)
            {
                continue;
            }

            await using IAsyncEnumerator<PromptHistoryEntry> entries = chain.Read(now.EngineOf(segments[part]), segments[part], part, record.IsMoved, part == before?.Part ? before : null, cancellation).GetAsyncEnumerator(cancellation);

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
                    throw new PromptException($"The conversation could not be read: {exception.Message}", exception);
                }

                yield return entries.Current;
            }
        }
    }

    /// <summary>
    /// Makes closing leave what is in the folders the application chose, for a session that is closed because it could not be opened.
    /// </summary>
    public void Abandon()
        => files.Abandon();

    /// <inheritdoc />
    public void Dispose()
        => _ = Close().ContinueWith(static task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
        => await Close();

    /// <inheritdoc />
    public async Task Finish(CancellationToken cancellation = default)
    {
        ToolCallScope.Waits();

        lock (gate)
        {
            finishing = true;
        }

        await inputs.End(cancellation);
        await forks.Ended(cancellation);

        // What waited for the conversation, such as a fork, comes before this.
        await turn.WaitAsync(cancellation);
        turn.Release();
        await output.Delivered(cancellation);
        cancellation.ThrowIfCancellationRequested();
        await Close();
    }

    /// <summary>
    /// Runs the request in the main conversation, with the session responding to it meanwhile.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The events of the turn.</returns>
    /// <exception cref="PromptException">The session is not waiting.</exception>
    private IAsyncEnumerable<PromptEvent> Direct(PromptRun run, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(Disposed);
        inputs.BeginRequest(run.Notes, () => Check(run));
        return Respond(run, Task.CompletedTask, cancellation);
    }

    // As a direct request, once its turn has come.
    private IAsyncEnumerable<PromptEvent> Queued(PromptRun run, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(Disposed);
        return Respond(run, inputs.QueueRequest(run.Notes, () => Check(run), cancellation), cancellation);
    }

    private void Check(PromptRun run)
    {
        CheckSchema(run.Schema);
        _ = run.Attachments.Prepare(run.Text, Engine);
    }

    private async IAsyncEnumerable<PromptEvent> Respond(PromptRun run, Task begun, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        await begun;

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
                catch (Exception exception)
                {
                    Exception told = exception.Reported(closing.IsCancellationRequested, cancellation);

                    if (told is not (OperationCanceledException or PromptException { Failure.Kind: PromptFailureKind.Disposed }))
                    {
                        Failed(told, run);
                    }

                    if (told == exception)
                    {
                        throw;
                    }

                    throw told;
                }

                PromptEvent happened = events.Current with { Work = run.Id };
                output.Publish(happened);
                yield return happened;
            }
        }
        finally
        {
            inputs.EndRequest();
        }
    }

    // Runs a piece of work for the queue of input, which goes on whatever this one fails with. What ended it is for the requests that were mixed into it.
    private async Task<Exception?> Work(PromptRun run)
    {
        List<string> messages = [];
        bool isInterrupted = false;

        try
        {
            await foreach (PromptEvent produced in Turn(run, closing.Token))
            {
                output.Publish(produced with { Work = run.Id });
                isInterrupted |= produced is PromptInterruptedEvent;

                if (produced is PromptMessageEvent message)
                {
                    messages.Add(message.Text);
                }
            }

            return isInterrupted ? PromptException.Interrupted(messages.Count > 0 ? string.Join("\n\n", messages) : null) : null;
        }
        catch (OperationCanceledException exception)
        {
            return PromptException.Closed(exception).With(string.Join("\n\n", messages));
        }
        catch (Exception exception)
        {
            Exception told = exception.Reported(closing.IsCancellationRequested);

            if (told is not PromptException { Failure.Kind: PromptFailureKind.Disposed })
            {
                Failed(told, run);
            }

            return told is PromptException failure ? failure.With(string.Join("\n\n", messages)) : told;
        }
    }

    // Reports what happens in the work that runs without being one of its own events.
    private void Publish(PromptEvent happened)
    {
        (string Id, Action<PromptEvent>? Aside)? work;

        lock (gate)
        {
            work = turnWork;
        }

        Publish(happened with { Work = work?.Id }, work?.Aside);
    }

    private bool IsReported(PromptEvent happened)
        => !happened.IsDetail || (isDetailed ?? settings.IsDetailReported);

    private void Shown(PromptToolOutputEvent shown)
    {
        if (!IsReported(shown))
        {
            return;
        }

        if (shown.TaskId is null)
        {
            Publish(shown);
        }
        else
        {
            output.Publish(shown);
        }
    }

    private void Publish(PromptEvent happened, Action<PromptEvent>? aside)
    {
        aside?.Invoke(happened);
        output.Publish(happened);
    }

    private void Failed(Exception exception, PromptRun run)
    {
        log.WorkFailed(Id, exception);
        Publish(new PromptFailureEvent { Failure = (exception as PromptException)?.Failure ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = exception.Message }, Exception = exception, Work = run.Id }, run.Aside);
    }

    private void OnStateEntered(PromptSessionState state)
    {
        log.State(Id, state);
        output.Publish(new PromptStateEvent { State = state });
    }

    /// <summary>
    /// Mixes the request into the work of the AI and waits for it to answer through the respond tool.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>One message with the answer.</returns>
    /// <exception cref="PromptException">The session is responding, or the request has a tool of its own, which the turn it is mixed into does not take.</exception>
    private IAsyncEnumerable<PromptEvent> Mixed(PromptRun run, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(Disposed);
        Check(run);
        PromptPendingAnswer pending = answers.Ask(run.Text, run.Schema);
        Task delivering = inputs.Deliver(new PromptQueuedInput(pending.Text, run.Attachments, pending.Id, run.Notes), cancellation);

        // What is refused at once was never asked.
        if (delivering.Exception?.InnerException is { } refused)
        {
            answers.Forget(pending.Id);
            ExceptionDispatchInfo.Throw(refused);
        }

        return Answered(run, pending, delivering, cancellation);
    }

    private async IAsyncEnumerable<PromptEvent> Answered(PromptRun run, PromptPendingAnswer pending, Task delivering, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        string answer;

        try
        {
            await delivering;
            answer = await pending.Answer.WaitAsync(cancellation);
        }
        finally
        {
            answers.Forget(pending.Id);
        }

        yield return new PromptMessageEvent { Text = answer, Work = run.Id };
    }

    /// <summary>
    /// Runs the request in a fork of the conversation, which is thrown away afterwards.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The events of the fork's turn.</returns>
    private IAsyncEnumerable<PromptEvent> Forked(PromptRun run, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(Closing);
        Check(run);
        CancellationToken stop;

        lock (gate)
        {
            stop = stopping.Token;
        }

        return Apart(run, forks.Begin(), stop, cancellation);
    }

    private async IAsyncEnumerable<PromptEvent> Apart(PromptRun run, IDisposable pending, CancellationToken stop, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        using IDisposable held = pending;
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token, stop);
        await using IAsyncEnumerator<PromptEvent> events = Apart(run, linked.Token).GetAsyncEnumerator(linked.Token);

        while (true)
        {
            try
            {
                if (!await events.MoveNextAsync())
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested && !cancellation.IsCancellationRequested && !closing.IsCancellationRequested)
            {
                throw PromptException.Interrupted(null);
            }

            yield return events.Current;
        }
    }

    private async IAsyncEnumerable<PromptEvent> Apart(PromptRun run, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        // The copy of the conversation may speak of the history file, which a session that was just loaded has yet to write.
        await WriteHistory(cancellation);
        PromptSession fork = Own(await Branch(null, cancellation, false, temporary: true));
        fork.settings.Apply(unassisted);

        try
        {
            // The request is part of the session's work, so it sees the files of it, as a helper does.
            await fork.files.Borrow(files.Share());

            await foreach (PromptEvent forked in fork.Direct(run with { Mode = PromptRequestMode.Direct }, cancellation))
            {
                yield return forked;
            }
        }
        finally
        {
            // The session may have moved to another provider meanwhile.
            await Discard(fork, fork.route.Current.Service);
        }
    }

    // What the AI did not hear of the tasks that ended, as input, when the session is to go on with it.
    private PromptQueuedInput? TaskResults()
    {
        // A session that is thrown away has nothing to go on with.
        if (isHelper || links.Current.IsTemporary || !settings.IsTaskFollowUpAllowed)
        {
            return null;
        }

        IReadOnlyList<string> reports = tasks.TakeUnreported();
        return reports.Count == 0 ? null : new PromptQueuedInput(string.Join("\n\n", [followUpText, .. reports]), [], null, []);
    }

    private void OnTaskStarted(string id, string description)
    {
        links.Update(record => record with { Tasks = [.. record.Tasks.Where(task => task.Id != id), Stored(id, description, PromptStoredTaskState.Running)] });
        links.Request();
    }

    private void OnTaskEnded(PromptTaskEvent ended)
    {
        // A task that the end of the session stops stays stored as running, for the next load to tell of.
        if (!tasksClosing)
        {
            links.Update(record => record with { Tasks = [.. record.Tasks.Where(task => task.Id != ended.Id || task.State != PromptStoredTaskState.Running)] });
        }

        output.Publish(ended);
        links.Request();
        idle.Touch();
        inputs.FollowUp();
    }

    private void Remember(IReadOnlyList<(string Id, string Description)> stopped)
    {
        if (stopped.Count == 0)
        {
            return;
        }

        links.Update(record => record with { Tasks = [.. record.Tasks.Where(task => !stopped.Any(gone => gone.Id == task.Id)), .. stopped.Select(gone => Stored(gone.Id, gone.Description, PromptStoredTaskState.Stopped))] });
        links.Request();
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

    private async Task<string> Delegate(string task, bool shareContext, PromptHelper? choice, CancellationToken cancellation = default)
    {
        ToolCallScope.Waits();
        using IDisposable pending = helpers.Begin();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        return await Help(task, shareContext, choice, linked.Token);
    }

    private async Task<string> Help(string task, bool shareContext, PromptHelper? choice, CancellationToken cancellation = default)
    {
        bool isReadOnly = isReading;
        (string Id, Action<PromptEvent>? Aside)? work;

        // Read before anything is waited for, as a helper in the background can start or end after the work that asked for it.
        lock (gate)
        {
            work = turnWork;
        }

        string run = Guid.NewGuid().ToString("N");
        ToolOrigin? origin = ToolCallScope.Origin;
        PromptProvider provider = Engine.Provider;
        bool isFailureTold = false;

        void Tell(PromptEvent happened)
        {
            isFailureTold |= happened is PromptFailureEvent;
            Publish(new PromptHelperEvent { Id = run, CallId = origin?.CallId, TaskId = origin?.TaskId, Helper = choice?.Name, Provider = provider, Happened = happened with { Work = work?.Id }, Work = work?.Id }, work?.Aside);
        }

        await delegating.WaitAsync(cancellation);

        try
        {
            (PromptSessionRecord source, PromptRoute now) = links.Read(record => (record, route.Current));
            provider = now.Engine.Provider;
            // Of the setup, and read first, since the route of one that cannot be used may lead nowhere.
            provider = choice is null ? provider : definitions.Create(choice.Setup, environment).Provider;
            PromptHelperRoute? chosen = choice is null ? null : now.Service.Route(choice.Setup);

            // A helper of another provider or account cannot continue the conversation itself, so it is handed over to it.
            bool handing = shareContext && chosen is not null && !chosen.ToRoute().Shares(now);
            IPromptToolService owner = chosen?.Service ?? now.Service;
            PromptSession helper;

            if (shareContext && !handing)
            {
                helper = Own(await Branch(null, cancellation, false, chosen, true));
            }
            else
            {
                PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
                PromptToolServiceOptions options = chosen is null ? new() { ApiKey = now.ApiKey, Setup = source.Setup, FromEnvironment = source.FromEnvironment } : new() { ApiKey = chosen.ApiKey, Setup = chosen.Setup, FromEnvironment = chosen.FromEnvironment };
                helper = Own(await owner.Create(options with { IsTemporary = true, WorkspacePath = source.WorkingFolder, Environment = environment }, cancellation));

                try
                {
                    (handing ? snapshot.Generalized() : snapshot).CopyTo(helper.settings);

                    if (handing)
                    {
                        helper.TakeOver(source);
                    }
                }
                catch
                {
                    await Discard(helper, owner);
                    throw;
                }
            }

            IDisposable? watching = null;

            try
            {
                watching = helper.Watch(happened =>
                {
                    if (happened is PromptUsageEvent or PromptWindowsEvent or PromptFailureEvent)
                    {
                        Tell(happened);
                    }
                });

                // A helper does not delegate, so it has no use for the choices and their keys.
                helper.settings.Helpers = [];
                helper.settings.Apply(unassisted);

                if (isReadOnly)
                {
                    // The work it helps with goes on without changing anything, whatever the session is allowed since.
                    helper.settings.Apply(new PromptSessionOptions { IsShellAllowed = false, IsWorkspaceWriteAllowed = false });
                }

                if (choice is not null)
                {
                    helper.settings.Model = choice.Model;
                    helper.settings.Effort = choice.Effort;
                }

                string asked;

                lock (gate)
                {
                    asked = turnText ?? string.Empty;
                }

                helper.isHelper = true;
                await helper.files.Borrow(files.Share());
                string answer = await helper.Request(shareContext ? $"{sharedNote}\n\nThe request the other AI is working on now:\n{asked}\n\nYour task:\n{task}" : $"{delegatedNote}\n\n{task}", null, cancellation);

                return answer.Length > 0 ? answer : "(the helper gave no answer)";
            }
            finally
            {
                // Everything it reported is told before its answer is given to the AI.
                await helper.output.Delivered();

                lock (gate)
                {
                    usage = usage.Plus(helper.Usage);
                }

                await Discard(helper, owner);
                watching?.Dispose();
            }
        }
        catch (Exception exception) when (!isFailureTold && !cancellation.IsCancellationRequested && exception is not (OperationCanceledException or PromptException { Failure.Kind: PromptFailureKind.Interrupted or PromptFailureKind.Disposed }))
        {
            // One that could not be started has no session to report it.
            Tell(new PromptFailureEvent { Failure = (exception as PromptException)?.Failure ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = exception.Message }, Exception = exception });
            throw;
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

        links.Update(record => record with { Earlier = segments, Handover = Guid.NewGuid().ToString("N")[..12], Since = 0, Received = false, IsMoved = true });

        lock (gate)
        {
            historyDue = true;
        }
    }

    private PromptSession Own(IPromptSession made)
        => made as PromptSession ?? throw new InvalidOperationException("A session the library makes is a session of the same kind.");

    /// <summary>
    /// Closes the session, which was made for one piece of work, and deletes it. One that cannot be deleted now is removed by the next program.
    /// </summary>
    /// <returns>A task that completes when it is gone.</returns>
    internal Task Discard()
        => Discard(this, route.Current.Service);

    // Closes a session that was made for one piece of work and deletes it.
    private async Task Discard(PromptSession helper, IPromptToolService owner)
    {
        await helper.DisposeAsync();

        try
        {
            await owner.Delete(helper.Id);
        }
        catch (Exception exception)
        {
            // What the session was made for is done, and a later program removes what is left of it.
            log.StorageProblem(helper.Id, $"A temporary session could not be removed: {exception.Message}");
        }
    }

    private async Task<PromptAnswer> Ask(PromptQuestion question, CancellationToken cancellation)
    {
        // A person may take long, and others need not wait for it.
        ToolCallScope.Waits();
        return settings.Asker is { } asker ? await asker(question, cancellation) : throw new InvalidOperationException("No one is available to answer questions right now.");
    }

    private async Task<TurnStart?> Begin(PromptRun run, CancellationToken running, CancellationToken persisting)
    {
        try
        {
            PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
            PromptSessionRecord effective = await Take(snapshot, run, running);
            await links.Write(running);
            List<string> given = [.. LostWork(effective), .. await Settle(snapshot), .. inputs.TakeNotes()];
            IPromptEngine engine = Engine;

            lock (gate)
            {
                if (engine.KeepsInstructions && effective.AiSessionId is not null && (instructions.IsKnown ? instructions.Text != effective.AllInstructions : effective.AllInstructions is not null))
                {
                    given.Add(effective.AllInstructions is null ? "The additional instructions given earlier in this conversation no longer apply." : $"The additional instructions for this conversation have changed. From now on follow these, in place of any given earlier:\n\n{effective.AllInstructions}");
                }
            }

            ToolEndpoint endpoint = await Serve(snapshot, effective, running);
            given.AddRange(await SaveImages(run.Attachments, running));
            await WriteHistory(running);
            string? handed = await HandOver(effective, run, running);
            return new TurnStart(effective, run.Schema is { } formatted ? engine.FormatSchema(formatted) : null, endpoint, given, handed);
        }
        catch (OperationCanceledException) when (running.IsCancellationRequested && !persisting.IsCancellationRequested)
        {
            return null;
        }
    }

    // Only while the AI is offered editing is an image it is given of use as a file.
    private async Task<IReadOnlyList<string>> SaveImages(IReadOnlyList<PromptAttachment> attachments, CancellationToken cancellation = default)
        => attachments.Count > 0 && tools.IsEditingImages ? await imageAttachments.Save(files.Session, storageName, attachments, cancellation) : [];

    private ITimer? Remind(TimeSpan? interval)
        => interval is { } every ? Time.CreateTimer(_ => _ = inputs.Remind(statusNote), null, every, every) : null;

    // Ends what was started while the workspace could be changed, before a prompt that is not to change it.
    private async Task<IReadOnlyList<string>> Settle(PromptSessionSettingsSnapshot snapshot)
    {
        isReading = !snapshot.IsWorkspaceWriteAllowed;

        if (!isReading)
        {
            hasWritten = true;
            return [];
        }

        IReadOnlyList<(string Id, string Description)> stopped = hasWritten ? await tasks.Clear() : [];
        hasWritten = false;
        return stopped.Count == 0 ? [] : [$"The workspace can only be read from now on, so these background tasks were stopped: {string.Join("; ", stopped.Select(task => $"{task.Id} ({task.Description.ReplaceLineEndings(" ")})"))}."];
    }

    // The record a prompt or an operation runs with: the settings it took and the model chosen for them, whatever is changed meanwhile.
    private async Task<PromptSessionRecord> Take(PromptSessionSettingsSnapshot snapshot, PromptRun? run, CancellationToken cancellation = default)
    {
        await Select(run?.Model ?? snapshot.Model, run?.Effort ?? snapshot.Effort, cancellation);
        return links.Update(snapshot.ApplyTo);
    }

    private Task<ToolEndpoint> Serve(PromptSessionSettingsSnapshot snapshot, PromptSessionRecord record, CancellationToken cancellation = default)
    {
        files.Configure(snapshot.Storage);
        return tools.Serve(new PromptToolOffer { Settings = snapshot, View = files.View(!snapshot.IsSystemAccessAllowed, !snapshot.IsWorkspaceWriteAllowed), Engine = Engine, Model = record.Model, IsHelper = isHelper }, cancellation);
    }

    // The settings, the record with them and the route, which belong together also when the session is just being moved to another provider.
    private (PromptSessionSettingsSnapshot Settings, PromptSessionRecord Record, PromptRoute Route) Situation()
        => links.Read(record =>
        {
            PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
            return (snapshot, snapshot.ApplyTo(record), route.Current);
        });

    // What a process is started with. A folder an AI writes while confined must not configure the tool that runs on this computer.
    private PromptEngineStart Start(PromptSessionRecord record, PromptRoute with, string? schema = null, ToolEndpoint? endpoint = null, IReadOnlyList<string>? attached = null)
        => record.ToStart(with.ApiKey, schema, endpoint, attached) with { IsUntrusted = environment.ToolProcesses?.Confines(record.WorkingFolder) == true };

    private async Task<string?> HandOver(PromptSessionRecord record, PromptRun run, CancellationToken cancellation = default)
    {
        if (record.Handover is not { } id || record.Received)
        {
            return null;
        }

        // What the current conversation holds itself, from a prompt that failed, is not handed to it again.
        List<PromptHistoryEntry> entries = await ReadSegments(record with { AiSessionId = null, ForkedFrom = null }, route.Current, record.Since, null, cancellation).ToListAsync(cancellation);
        entries.Reverse();
        int used = handover.Tokens(record.AllInstructions ?? string.Empty) + handover.Tokens(run.Text)
            + tools.Offered.Sum(tool => handover.Tokens($"{tool.Name}{tool.Description}{tool.InputSchema.GetRawText()}"))
            + run.Attachments.Sum(file => file.MediaType.StartsWith("image/", StringComparison.Ordinal) ? 1600 : file.Content.Length / 16);

        return handover.Write(id, entries, record.Since > 0, handover.Budget(record.Model?.ContextLimit, used), $"{storageName}/{HistoryName}");
    }

    // The session storage does not outlive the session object, so what a moved session can look up is written again when it is loaded.
    private async Task WriteHistory(CancellationToken cancellation = default)
    {
        // Only a wait can be cancelled, so that what has nothing to write does not fail where it did not before.
        if (!await writingHistory.WaitAsync(0, CancellationToken.None))
        {
            await writingHistory.WaitAsync(cancellation);
        }


        try
        {
            PromptSessionRecord record;

            lock (gate)
            {
                if (!historyDue)
                {
                    return;
                }

                // Before the writing, so that one that becomes due meanwhile is written as well.
                historyDue = false;
                record = links.Current;
            }

            try
            {
                List<PromptHistoryEntry> entries = await ReadSegments(record, route.Current, 0, null, cancellation).ToListAsync(cancellation);
                entries.Reverse();
                await files.Session.WriteText(HistoryName, handover.Document(entries), cancellation);
            }
            catch (Exception exception) when (exception is IOException or PromptException)
            {
                // The handover still says what matters most.
                log.StorageProblem(Id, $"The history of the session could not be written: {exception.Message}");
            }
            catch
            {
                lock (gate)
                {
                    historyDue = true;
                }

                throw;
            }
        }
        finally
        {
            writingHistory.Release();
        }
    }

    private async Task Received(string id, CancellationToken cancellation = default)
    {
        if (links.Current is { Received: false } record && record.Handover == id)
        {
            links.Update(received => received with { Received = true });
            await links.Write(cancellation);
        }
    }

    // Makes another provider, or another sign in of the same one, what the session runs on from now.
    private async Task Adopt(PromptSessionRecord record, PromptRoute next, CancellationToken cancellation = default)
    {
        bool moving = next.Engine.Provider != Engine.Provider;
        PromptRunning? running = Describe(record);
        bool different;
        await links.Replace(record, () =>
        {
            route.Replace(next);

            if (moving)
            {
                settings.Generalize();
            }
        }, cancellation);

        lock (gate)
        {
            instructions = default;
            different = running != model;
            model = running;
        }

        if (different && running is not null)
        {
            Publish(new PromptModelEvent { Running = running });
        }

        await Release(true);
        links.Request();
    }

    private void CheckMovable()
    {
        PromptSessionState state = inputs.State;

        if (state != PromptSessionState.Waiting)
        {
            throw PromptException.Busy($"A session can only be moved while it is waiting, and it is {state.ToString().ToLowerInvariant()}.");
        }

        if (tasks.IsBusy)
        {
            throw new PromptException(PromptFailureKind.WrongState, "A session cannot be moved while background tasks of it run.", "tasks_running");
        }
    }

    /// <inheritdoc />
    public Task Switch(PromptSetup setup, CancellationToken cancellation = default)
        => Told(Change(setup, null, cancellation), cancellation);

    /// <summary>
    /// Moves the session to another setup as <see cref="Switch(PromptSetup, CancellationToken)" /> does, with a route that was found for it.
    /// </summary>
    /// <param name="route">What the session runs on from now.</param>
    /// <param name="cancellation">Cancels the move.</param>
    /// <returns>A task that completes when the session has moved.</returns>
    /// <exception cref="PromptException">The session works, or the conversation cannot be taken along.</exception>
    internal Task Switch(PromptHelperRoute route, CancellationToken cancellation = default)
        => Told(Change(route.Setup, route, cancellation), cancellation);

    private async Task Change(PromptSetup setup, PromptHelperRoute? chosen = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        PromptException.ThrowIfClosed(Closing);

        CheckMovable();
        ToolCallScope.Waits();

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token);

        try
        {
            PromptException.ThrowIfClosed(Disposed);

            CheckMovable();

            (_, PromptSessionRecord source, PromptRoute now) = Situation();
            PromptHelperRoute found = chosen ?? now.Service.Route(setup);
            PromptRoute next = found.ToRoute();
            bool moving = !next.Shares(now);

            if (moving)
            {
                // A conversation that is left behind has to be one of its own, not one the tool was yet to make.
                PromptBranch own = await now.Engine.Materialize(Start(source, now), linked.Token);
                source = source with { AiSessionId = own.AiSessionId, ForkedFrom = own.ForkedFrom, ForkedAt = own.ForkedAt };
            }

            PromptSessionRecord target = moving ? source.MovedTo(found) : source with { Engine = next.Engine, Setup = found.Setup, FromEnvironment = found.FromEnvironment };
            await Adopt(target, next, linked.Token);

            if (moving)
            {
                lock (gate)
                {
                    historyDue = target.Earlier.Count > 0;
                }

                await WriteHistory(linked.Token);
            }

            log.Moved(Id, moving ? $"moved to {next.Engine.Identifier}" : "given another sign in");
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
            links.Update(record => record with
            {
                EndedBecause = turnFailure is null && record.EndedBecause == start.Record.EndedBecause ? null : record.EndedBecause,
                Tasks = [.. record.Tasks.Where(task => task.State == PromptStoredTaskState.Running || !start.Record.Tasks.Contains(task))]
            });
            instructions = (true, start.Record.AllInstructions);
        }

        inputs.NotesArrived();

        if (start.Record.EndedBecause is not null || start.Record.Tasks.Any(task => task.State != PromptStoredTaskState.Running))
        {
            links.Request();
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

        PromptRoute now = route.Current;
        IPromptEngine engine = now.Engine;

        if (engine.CanPersist)
        {
            using PrivateFolder folder = new();
            IReadOnlyList<string> paths = engine.NeedsFiles ? await WriteFiles(folder, attachments, cancellation) : [];

            await foreach (PromptEngineEvent output in Converse(start, prompting, paths, cancellation))
            {
                yield return output;
            }

            yield break;
        }

        await Release(false);
        PromptEngineStart given = Start(start.Record, now, start.Schema, start.Endpoint);
        using IPrivateFolder own = given.Folder;
        IReadOnlyList<string> files = engine.NeedsFiles ? await WriteFiles(own, attachments, cancellation) : [];
        (ProcessStartInfo command, string text) = attachments.Count == 0 ? (engine.CreateStart(given), engine.Plain(prompting)) : (engine.CreateAttachmentStart(given with { Files = files }), engine.Frame(prompting with { Files = files }));

        await foreach (PromptEngineEvent output in runner.Run(engine, command, text, cancellation))
        {
            yield return output;
        }
    }

    // Runs a prompt in the process the session keeps, which takes more input while it works.
    private async IAsyncEnumerable<PromptEngineEvent> Converse(TurnStart start, PromptInput prompting, IReadOnlyList<string> paths, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        IPromptProcess? before = live;
        IPromptProcess process = await Open(start.Record, start.Schema, start.Endpoint, cancellation);
        bool reused = before is not null && ReferenceEquals(before, process);
        bool handed = Hand(process, cancellation);
        PromptInput sent = handed ? inputs.Attach(process, Engine, prompting) : prompting;
        sent = paths.Count > 0 ? sent with { Attachments = [], Files = paths } : sent;
        IAsyncEnumerator<PromptEngineEvent> events = process.Run(sent, cancellation).GetAsyncEnumerator(cancellation);

        try
        {
            cancellation.ThrowIfCancellationRequested();
            bool first = true;

            while (true)
            {
                PromptEngineEvent? output = null;

                try
                {
                    if (!await events.MoveNextAsync())
                    {
                        break;
                    }

                    output = events.Current;
                }
                catch (PromptException) when (first && reused && process.HasDied && !cancellation.IsCancellationRequested && !TurnInterrupted)
                {
                }

                if (output is null || (first && reused && output.Kind == PromptEngineEventKind.Failed && !process.IsRunning && !cancellation.IsCancellationRequested && !TurnInterrupted))
                {
                    await events.DisposeAsync();
                    process = await Open(start.Record, start.Schema, start.Endpoint, cancellation);
                    _ = Hand(process, cancellation);
                    inputs.Reattach(process);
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
            inputs.Detach();
            active = null;

            if (handed && (cancellation.IsCancellationRequested || TurnForced))
            {
                await Release(true);
            }
        }
    }

    // Under the lock, so that an interrupt either sees the process or has cancelled by now.
    private bool Hand(IPromptProcess process, CancellationToken cancellation)
    {
        lock (gate)
        {
            active = cancellation.IsCancellationRequested ? null : process;
            return active is not null;
        }
    }

    private async Task<IReadOnlyList<string>> WriteFiles(IPrivateFolder folder, IReadOnlyList<PromptAttachment> attachments, CancellationToken cancellation = default)
    {
        List<string> files = [];

        foreach ((int index, PromptAttachment attachment) in attachments.Index())
        {
            files.Add(await folder.Write($"attachment-{index}{attachment.MediaType.ToExtension()}", attachment.Content, cancellation));
        }

        return files;
    }

    private async Task<IPromptProcess> Launch(PromptSessionRecord record, string? schema, ToolEndpoint? endpoint, CancellationToken cancellation = default)
    {
        PromptRoute now = route.Current;
        IPromptEngine engine = now.Engine;
        Version? version = await Supported(engine, cancellation);
        PromptEngineStart given = Start(record, now, schema, endpoint) with { ToolVersion = version, Trace = log.Trace(Id), Folder = new PrivateFolder(name: Id) };

        try
        {
            await engine.Prepare(given, cancellation);
            log.ProcessStarted(Id, engine.Identifier);
            return runner.Open(engine, engine.CreatePersistentStart(given), given);
        }
        catch
        {
            given.Folder.Dispose();
            throw;
        }
    }

    private async Task<Version?> Supported(IPromptEngine engine, CancellationToken cancellation = default)
    {
        Version? version = await engine.ReadVersion(false, cancellation);

        // The tool may have been updated since it was read.
        if (version is not null && engine.Support?.Refusal(engine.Identifier, version) is not null)
        {
            version = await engine.ReadVersion(true, cancellation);
        }

        return version is not null && engine.Support?.Refusal(engine.Identifier, version) is { } refusal ? throw new PromptException(new PromptFailure { Kind = PromptFailureKind.ToolMissing, Message = refusal, Code = "unsupported_version", IsRetryable = false }) : version;
    }

    private async Task<IPromptProcess> Open(PromptSessionRecord effective, string? schema, ToolEndpoint? endpoint, CancellationToken cancellation = default)
    {
        if (live is { IsRunning: true } running && spawnedFrom is { } started && started.SameProcess(effective) && (Engine.SchemaPerTurn || spawnedSchema == schema) && spawnedTools == endpoint)
        {
            return running;
        }

        await Release(true);
        spawnedFrom = effective;
        spawnedSchema = schema;
        spawnedTools = endpoint;
        live = await Launch(effective, schema, endpoint, cancellation);
        return live;
    }

    private async Task<IPromptSession> Branch(PromptHistoryPoint? at, CancellationToken cancellation = default, bool exclusive = true, PromptHelperRoute? onto = null, bool temporary = false, DateTimeOffset? before = null, PromptSessionFolders? own = null)
    {
        PromptException.ThrowIfClosed(Disposed);

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);

        if (exclusive)
        {
            await turn.WaitAsync(linked.Token);
        }

        try
        {
            PromptException.ThrowIfClosed(Disposed);

            (PromptSessionSettingsSnapshot snapshot, PromptSessionRecord source, PromptRoute now) = Situation();
            IReadOnlyList<PromptSegment> segments = source.ToLink().Segments;
            int part = at?.Part ?? segments.Count - 1;
            PromptSegment chosen = part >= 0 && part < segments.Count ? segments[part] : throw new PromptException(PromptFailureKind.NotFound, "The session has no conversation at that entry.", "point_missing");

            if (at is not null && chosen.Conversation is null)
            {
                throw new PromptException(PromptFailureKind.NotFound, "The session has no conversation to branch at a point of.", "point_missing");
            }

            PromptRoute held = now.Of(chosen);

            if (at is { } place)
            {
                await CheckPoint(held.Engine, chosen, place, source.IsMoved, before, linked.Token);
            }

            bool moving = !held.Shares(now);
            PromptSessionRecord basis = source.On(held.Engine, chosen);
            held = onto?.ToRoute() ?? held;
            PromptBranch branch = new();

            if (chosen.Conversation is not null)
            {
                PromptEngineStart origin = Start(basis, held);
                branch = at is null && before is { } moment ? await held.Engine.BranchFinished(origin, moment, linked.Token) : await held.Engine.Branch(origin, at is { } point ? point with { Part = 0 } : null, linked.Token);
            }

            // One that is asked at once and thrown away needs no copy of its own.
            if (!temporary)
            {
                branch = await Own(held, basis, branch, linked.Token);
            }

            Guid id = Guid.NewGuid();
            string folder = source.WorkspacePath ?? store.GetWorkspaceFolder(id);
            IPromptSession fork;
            IPromptSessionLock locked = await store.Locks.Take(id, false, linked.Token);
            bool isStored = false;

            try
            {
                Directory.CreateDirectory(folder);

                // A fork that is thrown away again never goes back to an earlier conversation, so it needs no copy of one.
                IReadOnlyList<PromptSegment> earlier = temporary ? [.. segments.Take(part)] : await Copies(now, source, [.. segments.Take(part)], linked.Token);
                PromptSessionLink link = basis.ToLink() with { Id = id, LastLoaded = Time.GetUtcNow(), WorkingFolder = folder, AiSessionId = branch.AiSessionId, ForkedFrom = branch.ForkedFrom, ForkedAt = branch.ForkedAt, Earlier = earlier, Retired = [], Unfinished = null, IsTemporary = temporary, Tasks = [.. basis.Tasks.Where(task => task.State != PromptStoredTaskState.Running)] };
                link = onto is null ? link : link with { Setup = onto.Setup, FromEnvironment = onto.FromEnvironment };
                await store.Save(link, linked.Token);
                isStored = true;
                fork = opener.Open(link, held.Service, held.Engine, held.ApiKey, locked, environment, own);
            }
            catch
            {
                // A branch that could not be opened is not to stay behind, where nobody knows of it.
                if (isStored)
                {
                    try
                    {
                        await store.Delete(id);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        log.StorageProblem(Id, $"The branch that could not be opened stays stored: {exception.Message}");
                    }
                }

                if (source.WorkspacePath is null)
                {
                    RemoveFolder(folder);
                }

                locked.Dispose();
                throw;
            }

            if (fork is PromptSession inheriting && !moving && at is null)
            {
                // The branch holds what this conversation was told.
                lock (gate)
                {
                    inheriting.instructions = instructions;
                }
            }

            if (fork.Configuration is PromptSessionSettings target)
            {
                (moving ? snapshot.Generalized() : snapshot).CopyTo(target);
            }

            log.Moved(Id, $"forked into session {fork.Id}");

            return fork;
        }
        catch (IOException exception)
        {
            throw new PromptException($"The session could not be branched: {exception.Message}", exception);
        }
        finally
        {
            if (exclusive)
            {
                turn.Release();
            }
        }
    }

    // A tool that only branches at the first prompt is made to copy now, so that the branch neither has what the original does until then nor writes to it.
    private async Task<PromptBranch> Own(PromptRoute held, PromptSessionRecord record, PromptBranch branch, CancellationToken cancellation = default)
        => branch is { AiSessionId: null, ForkedFrom: not null } ? await held.Engine.Materialize(Start(record with { AiSessionId = null, ForkedFrom = branch.ForkedFrom, ForkedAt = branch.ForkedAt }, held), cancellation) : branch;

    // The tools take a place that is not in the conversation, such as one from before a rewind, for the exchange nearest to it.
    private async Task CheckPoint(IPromptEngine held, PromptSegment segment, PromptHistoryPoint at, bool isMoved, DateTimeOffset? before, CancellationToken cancellation = default)
    {
        if (!await chain.Read(held, segment, at.Part, isMoved, null, cancellation).AnyAsync(entry => entry.Point == at && !(entry.Time >= before), cancellation))
        {
            throw new PromptException(PromptFailureKind.NotFound, "The conversation has no exchange at that entry.", "point_missing");
        }
    }

    // Gives a branch conversations of its own for the earlier segments too, as it may return to them and write to them.
    private async Task<IReadOnlyList<PromptSegment>> Copies(PromptRoute now, PromptSessionRecord record, IReadOnlyList<PromptSegment> segments, CancellationToken cancellation = default)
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
                PromptRoute held = now.Of(segment);
                PromptSessionRecord origin = record.On(held.Engine, segment);
                copy = await Own(held, origin, await held.Engine.Branch(Start(origin, held), null, cancellation), cancellation);
                made[(segment.Provider, conversation)] = copy;
            }

            copies.Add(segment with { AiSessionId = copy.AiSessionId, ForkedFrom = copy.ForkedFrom, ForkedAt = copy.ForkedAt });
        }

        return copies;
    }

    private async Task<TResult> Operate<TResult>(Func<IPromptProcess, CancellationToken, Task<TResult>> operation, CancellationToken cancellation = default, bool isInterruptible = false)
    {
        PromptException.ThrowIfClosed(Closing);
        ToolCallScope.Waits();

        if (!Engine.CanPersist)
        {
            throw new PromptException(PromptFailureKind.Unsupported, $"{Engine.Identifier} cannot do this.");
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        using CancellationTokenSource interruption = new();
        TResult result = default!;
        CancellationToken stop;

        lock (gate)
        {
            stop = stopping.Token;
        }

        if (!isInterruptible)
        {
            await turn.WaitAsync(linked.Token);
        }
        else if (await Hold(interruption, stop, linked.Token))
        {
            lock (gate)
            {
                turnWork = (Guid.NewGuid().ToString("N"), null);
            }
        }
        else
        {
            output.Publish(new PromptInterruptedEvent { Work = Guid.NewGuid().ToString("N") });
            return result;
        }

        try
        {
            using CancellationTokenSource running = CancellationTokenSource.CreateLinkedTokenSource(linked.Token, interruption.Token);

            try
            {
                PromptException.ThrowIfClosed(Disposed);
                using IPromptPlace? place = isInterruptible ? AskPlace() : null;
                await (place?.Ready ?? Task.CompletedTask).WaitAsync(running.Token);

                PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
                PromptSessionRecord effective = await Take(snapshot, null, running.Token);
                ToolEndpoint endpoint = await Serve(snapshot, effective, running.Token);
                IPromptProcess process = await Open(effective, null, endpoint, running.Token);

                if (!Hand(process, running.Token))
                {
                    running.Token.ThrowIfCancellationRequested();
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
                throw new PromptException(failure);
            }

            if (isInterruptible && TurnInterrupted)
            {
                Publish(new PromptInterruptedEvent());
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
                    turnWork = null;
                    turnPlace = null;
                }

                await tools.Finish();
            }

            idle.Touch();
            turn.Release();
        }
    }

    private PromptRunning? Describe(PromptSessionRecord record)
        => record.Model?.Running(record.Engine.Provider, record.ModelSettings);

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

        try
        {
            await process.DisposeAsync();
        }
        finally
        {
            Retire(process.Conversation);
        }
    }

    // Work that ended early can leave a conversation that was not told of yet, which has to go with a session that is thrown away.
    private void Retire(string? conversation)
        => links.Update(record => !record.IsTemporary || conversation is null || conversation == record.AiSessionId || conversation == record.ForkedFrom ? record : record with { Retired = [.. record.Retired, record.ToLink().Current with { AiSessionId = conversation }] });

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
                if (!Engine.CanPersist)
                {
                    await Release(false);
                }
                else if (Stale)
                {
                    await Release(true);
                }
                else if (idle.IsOver)
                {
                    await Rest();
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

    // Ends the process of a session that was idle, for whoever holds the turn, so that a prompt that comes just now waits for that and starts another.
    private async Task Rest()
    {
        if (inputs.State != PromptSessionState.Waiting || tasks.IsBusy)
        {
            idle.Touch();
            return;
        }

        if (live is not null)
        {
            log.ProcessReleased(Id);
            await Release(false);
        }
    }

    private Task Close()
    {
        // First, so that what is stored at the end is what the settings are left at.
        settings.Close();
        inputs.Close();
        idle.Dispose();
        Task closed;

        lock (gate)
        {
            if (!disposed)
            {
                disposed = true;
                hold?.End();
                disposal = Task.Run(CleanUp, CancellationToken.None);
            }

            closed = disposal!;
        }

        closing.Cancel();

        // One that is at work is stopped, and one that is idle is asked to exit, so that it can write down what it still has to.
        active?.Stop();
        return closed;
    }

    private async Task CleanUp()
    {
        try
        {
            await forks.Ended();
            await turn.WaitAsync();

            try
            {
                // What one part leaves undone must not keep the others from ending what they started.
                await End(() => Release(false));
                tasksClosing = true;
                await End(() => tasks.DisposeAsync().AsTask());
                await End(() => tools.DisposeAsync().AsTask());
                await End(() => helpers.Ended());
                await End(RemoveHistory);
                await End(() => files.DisposeAsync().AsTask());
                await End(Store);
            }
            finally
            {
                turn.Release();
            }
        }
        finally
        {
            await End(inputs.Finish);
            output.Complete();
            await End(() => teardown);
            hold?.Dispose();
        }
    }

    private Task Store()
    {
        DateTimeOffset? prompted;

        lock (gate)
        {
            prompted = lastPrompted;
        }

        if (prompted is { } moment)
        {
            Note(moment, TimeSpan.Zero);
        }

        return links.Close();
    }

    private async Task End(Func<Task> part)
    {
        try
        {
            await part();
        }
        catch (Exception exception)
        {
            log.CloseFailed(Id, exception);
        }
    }

    private async Task RemoveHistory()
    {
        if (!files.IsBorrowed)
        {
            return;
        }

        try
        {
            await files.Session.Delete(HistoryName);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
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

            links.Request();
        }

        idle.Reset();
        Tidy();
    }

    // Ends the process when it is no longer wanted, once the session is not at work.
    private void Tidy()
    {
        lock (gate)
        {
            if (disposed || teardownScheduled || live is null)
            {
                return;
            }

            teardownScheduled = true;
            teardown = Task.WhenAll(teardown, Task.Run(TearDown, CancellationToken.None));
        }
    }

    private async Task Select(PromptModelTarget target, PromptEffortTarget effort, CancellationToken cancellation)
    {
        if (await route.Select(new PromptModelRequest { Model = target, Effort = effort }, cancellation) is not { } selection)
        {
            return;
        }

        List<string> notes = [.. selection.Notes];
        bool isLatest = selection is { Latest: not null, LatestVersion: not null };
        PromptSessionRecord before = links.Current;
        PromptSessionRecord chosen = links.Update(record => record with { Model = selection.Model, ModelSettings = selection.Settings, RanModel = isLatest ? selection.Latest : record.RanModel, RanVersion = isLatest ? selection.LatestVersion : record.RanVersion });

        if (isLatest && before.RanModel == selection.Latest && before.RanVersion is { } ran && selection.LatestVersion!.CompareVersion(ran) > 0)
        {
            notes.Add($"{selection.LatestName} now runs version {selection.LatestVersion}, up from {ran}.");
        }

        PromptRunning changed = Describe(chosen)!;
        bool different;

        lock (gate)
        {
            different = changed != model;
            model = changed;
        }

        foreach (string note in notes)
        {
            Publish(new PromptNoticeEvent { Text = note, IsModelChange = true });
        }

        if (different)
        {
            Publish(new PromptModelEvent { Running = changed });
        }

        log.ModelChanged(Id, $"{chosen.Engine.Identifier} runs {selection.Model.Id} for {target} and {effort}");
    }

    private sealed record TurnStart(PromptSessionRecord Record, string? Schema, ToolEndpoint? Endpoint, IReadOnlyList<string> Notes, string? Handover);
}
