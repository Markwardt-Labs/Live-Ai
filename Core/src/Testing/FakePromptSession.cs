namespace Markwardt.LiveAi.Testing;

/// <summary>
/// An <see cref="IPromptSession" /> for tests that answers from a script instead of running a command line tool. Prompts go through the real request pipeline, so everything built on <see cref="IPromptSession.Request" /> works as it does in production: files, structured answers, options and events. Script the answers with <see cref="Reply(object)" />, <see cref="Fail(Exception)" />, <see cref="Hang" /> and <see cref="ReplyWith" />, and look at what was asked in <see cref="Prompts" />. Nothing is stored and no process, port or file is made.
/// </summary>
public sealed class FakePromptSession : IPromptSession
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FakePromptSession" /> class.
    /// </summary>
    /// <param name="apiKey">The API key the session was made with, which is only kept for a test to look at.</param>
    /// <param name="time">The clock the session's prompt times run on, or <see langword="null" /> for the system's. Give a <see cref="TimeProvider" /> that the test controls to test code that waits without waiting.</param>
    /// <param name="provider">The provider the session reports that it runs on.</param>
    public FakePromptSession(string? apiKey = null, TimeProvider? time = null, PromptProvider provider = PromptProvider.Claude)
        : this(apiKey, time, provider, null)
    {
    }

    // A request in a fork works with the session storage and the temporary folder of the session it forks, which clears them.
    private FakePromptSession(string? apiKey, TimeProvider? time, PromptProvider provider, FakePromptSession? lender)
    {
        sessionStore = lender?.sessionStore ?? new MemoryStore();
        tempStore = lender?.tempStore ?? new MemoryStore();
        isBorrowing = lender is not null;
        this.time = time ?? TimeProvider.System;
        ApiKey = apiKey;
        Provider = provider;
        Setup = provider switch
        {
            PromptProvider.Codex => new CodexSetup(),
            PromptProvider.Copilot => new CopilotSetup(),
            PromptProvider.Local => new LocalSetup(),
            _ => new ClaudeSetup()
        };
        requester = new PromptRequester(new Executor(this), closing.Token);
        Id = Guid.NewGuid().ToString("N");
        WorkspacePath = DefaultWorkspace();
        PromptLibraryTools library = new();
        MemoryStore files = new();
        Dictionary<string, IStore> places = new() { [library.SessionName] = sessionStore, [library.TempName] = tempStore };
        MountedStore writable = new(files, places);
        MountedStore readable = new(new ReadOnlyStore(files), places);
        Workspace = new CurrentStore(() => settings!.IsWorkspaceWriteAllowed ? writable : readable);
        settings = new PromptSessionSettings(new PromptSessionRecord { Id = Guid.NewGuid(), Engine = new ClaudeEngine(), WorkingFolder = string.Empty, LastLoaded = this.time.GetUtcNow() }, [.. library.GetReservedNames(), LibraryToolNames.Respond]);
    }

    private readonly IPromptSchema schemas = new PromptSchema();

    private readonly IPromptToolRunner runner = new PromptToolRunner();

    private readonly object gate = new();

    private readonly SemaphoreSlim turn = new(1, 1);

    private readonly CancellationTokenSource closing = new();

    private readonly Queue<Script> scripts = new();

    private readonly List<Exchange> exchanges = [];

    private readonly List<string> notes = [];

    private readonly List<PromptTaskEvent> ended = [];

    private readonly IPromptRequester requester;

    private readonly TimeProvider time;

    private readonly Broadcast<PromptEvent> output = new();

    private readonly List<Queued> queued = [];

    private readonly List<Queued> delivered = [];

    // What came during a direct request or a stop.
    private readonly List<Queued> later = [];

    private readonly IPending forks = new Pending();

    private readonly List<SharedFolder> shared = [];

    private Func<FakePrompt, CancellationToken, IAsyncEnumerable<PromptEvent>>? responder;

    private readonly PromptSessionSettings settings;

    private PromptUsage usage = new();

    private CancellationTokenSource? turnInterrupt;

    private bool turnInterrupted;

    private int halts;

    // Is cancelled when everything is stopped, for what does not hold the conversation.
    private CancellationTokenSource stopping = new();

    // What waited already when the running work began, and is not joined to it.
    private readonly HashSet<Queued> standing = new(ReferenceEqualityComparer.Instance);

    private PromptUnfinishedWork? unfinished;

    private PromptUnfinishedWork? noted;

    private PromptContext context = new() { Tokens = 0 };

    private int compactions;

    private int calls;

    private Exchange? running;

    private bool? isDetailed;

    private readonly IPromptServerStates servers = new PromptServerStates();

    private readonly ConcurrentDictionary<string, string?> broken = new();

    private int part;

    private bool ending;

    private bool disposed;

    private PromptSessionState state = PromptSessionState.Waiting;

    private bool givenWorkspace;

    private DateTimeOffset? lastPrompted;

    private PromptRunning? model;

    private TaskCompletionSource idle = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Task pumping = Task.CompletedTask;

    private Task? finishing;

    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly IProviderDefinition.IFactory definitions = new IProviderDefinition.Factory();

    private readonly IStore sessionStore;

    private readonly IStore tempStore;

    private readonly bool isBorrowing;

    private readonly PromptFolderRules folderRules = new(null);

    /// <summary>
    /// Gets which session holds each temporary folder, shared with its branches and the prompter that keeps it.
    /// </summary>
    internal ConcurrentDictionary<string, FakePromptSession> TempFolders { get; init; } = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public string Id { get; private set; }

    /// <inheritdoc />
    public PromptProvider Provider { get; private set; }

    /// <inheritdoc />
    public string WorkspacePath { get; private set; }

    /// <inheritdoc />
    public IStore Workspace { get; }

    /// <summary>
    /// Gets or sets what is told of every branch made of the session, which is how a fake prompter keeps the branches of its sessions so that they can be loaded.
    /// </summary>
    internal Action<FakePromptSession>? Branched { get; set; }

    /// <summary>
    /// Gets what gives the environment the session runs in, which is an empty one for a session no fake prompter made.
    /// </summary>
    internal Func<PromptEnvironment> Environment { get; init; } = () => new();

    /// <summary>
    /// Gets what finds the places of the server of a setup, which the sessions of a fake prompter share.
    /// </summary>
    internal Func<PromptSetup, IPromptPlaces?> Places { get; init; } = _ => null;

    /// <summary>
    /// Gets the setup the session runs with, as it was given.
    /// </summary>
    public PromptSetup Setup { get; internal set; }

    /// <summary>
    /// Gets or sets what the session runs with that came from the environment and not from the setup.
    /// </summary>
    internal PromptEnvironmentParts FromEnvironment { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the session was made for one piece of work and is thrown away after it, so that no end of a background task starts more.
    /// </summary>
    internal bool IsTemporary { get; set; }

    /// <summary>
    /// Gets a value indicating whether the caller gave the workspace folder.
    /// </summary>
    internal bool HasWorkspace
    {
        get
        {
            lock (gate)
            {
                return givenWorkspace;
            }
        }
    }

    /// <summary>
    /// Gets when a prompt last ran, or <see langword="null" /> when none has.
    /// </summary>
    internal DateTimeOffset? LastPrompted
    {
        get
        {
            lock (gate)
            {
                return lastPrompted;
            }
        }
    }

    /// <summary>
    /// Gets the configuration as it would be stored.
    /// </summary>
    internal PromptSessionOptions Stored => settings.Snapshot().ToOptions() with { Tools = null, McpServers = null, Asker = null, Search = null, ImageGeneration = null };

    /// <summary>
    /// Gets a task that completes when the session was disposed and its work has ended.
    /// </summary>
    internal Task Closed => closed.Task;

    /// <summary>
    /// Gets the folders the session was given read access to and that were not taken back, in the order they were given.
    /// </summary>
    public IReadOnlyList<string> SharedFolders
    {
        get
        {
            lock (gate)
            {
                return [.. shared.Select(folder => folder.Folder)];
            }
        }
    }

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
    /// <remarks>The fake runs a model of its own, <c>Fake</c> and the capability (<c>Fake Max</c>), at the effort asked for, from the first prompt on.</remarks>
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

    /// <summary>
    /// Gets the API key the session was made with, or <see langword="null" /> for none.
    /// </summary>
    public string? ApiKey { get; private set; }

    /// <summary>
    /// Gets how many times the session was compacted.
    /// </summary>
    public int Compactions
    {
        get
        {
            lock (gate)
            {
                return compactions;
            }
        }
    }

    /// <summary>
    /// Gets or sets what <see cref="GetContext(CancellationToken)" /> reports, which is no tokens in a window of unknown size until a test sets it.
    /// </summary>
    public PromptContext Context
    {
        get
        {
            lock (gate)
            {
                return context;
            }
        }

        set
        {
            lock (gate)
            {
                context = value;
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether input sent while the session works is taken into the running prompt, where it shows in <see cref="FakePrompt.Steered" />. When <see langword="false" />, it waits and runs as the next work, as input does that the AI did not record before the prompt was interrupted or failed.
    /// </summary>
    public bool ReadsSteeredInput { get; set; } = true;

    /// <summary>
    /// Gets the prompts the session started, in order, as the real session would have run them.
    /// </summary>
    public IReadOnlyList<FakePrompt> Prompts
    {
        get
        {
            lock (gate)
            {
                return [.. exchanges.Select(exchange => exchange.Prompt)];
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the session was disposed.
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

    // Whether nothing new is taken, though what was asked before may still run.
    private bool IsClosing
    {
        get
        {
            lock (gate)
            {
                return disposed || ending;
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

    // Only what the provider's tool takes is asked of it, so nothing is started.
    private IPromptEngine Engine => definitions.Create(Setup, Environment()).CreateEngine();

    /// <inheritdoc />
    public void Apply(PromptSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        settings.Apply(options);
    }

    /// <summary>
    /// Scripts the answer to the next prompt that has none scripted yet: a string is one message, an <see cref="PromptEvent" /> is that event, and any other object is written as JSON, which is what a structured answer is. For a prompt with a schema, a last message that does not follow it fails the prompt as <see cref="PromptFailureKind.InvalidOutput" />.
    /// </summary>
    /// <param name="reply">The answer.</param>
    /// <returns>This session, for chaining.</returns>
    [RequiresUnreferencedCode("The type of the answer is written by reflection.")]
    [RequiresDynamicCode("The type of the answer is written by code made at run time.")]
    public FakePromptSession Reply(object reply)
        => Reply(reply switch
        {
            PromptEvent output => output,
            string text => new PromptMessageEvent { Text = text },
            _ => new PromptMessageEvent { Text = PromptJson.Serialize(reply) }
        });

    /// <summary>
    /// Scripts a text as the answer to the next prompt that has none scripted yet, which for a structured answer is its JSON.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession Reply(string text)
        => Reply(new PromptMessageEvent { Text = text });

    /// <summary>
    /// Scripts an object as the answer to the next prompt that has none scripted yet, written as JSON by generated code.
    /// </summary>
    /// <typeparam name="TReply">The type of the object.</typeparam>
    /// <param name="reply">The object.</param>
    /// <param name="type">How the type is written.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession Reply<TReply>(TReply reply, JsonTypeInfo<TReply> type)
        => Reply(PromptJson.Serialize(reply, type));

    /// <summary>
    /// Scripts the events of the next prompt that has none scripted yet, in order: messages, tool calls, usage and so on. A helper's run is played with <see cref="PromptHelperEvent"/>s, whose usage counts into <see cref="Usage"/> as a real helper's does.
    /// </summary>
    /// <param name="events">The events.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession Reply(params PromptEvent[] events)
        => Enqueue((_, _) => events.ToAsyncEnumerable());

    /// <summary>
    /// Scripts a failure for the next prompt that has none scripted yet, thrown before it reports anything.
    /// </summary>
    /// <param name="failure">The error.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession Fail(Exception failure)
        => Enqueue((_, _) => Failing(failure));

    /// <summary>
    /// Scripts a failure of no particular kind for the next prompt that has none scripted yet.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession Fail(string message)
        => Fail(new PromptException(message));

    /// <summary>
    /// Scripts a failure of a kind for the next prompt that has none scripted yet, as an application that acts on <see cref="PromptException.Failure" /> is tried with.
    /// </summary>
    /// <param name="failure">What goes wrong.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession Fail(PromptFailure failure)
        => Fail(new PromptException(failure));

    /// <summary>
    /// Makes an MCP server of the application's one that cannot be connected to from the next prompt on, or one that can again. The fake reports every other server of <see cref="IPromptSessionTransientConfiguration.McpServers" /> as connected, without starting or reaching any.
    /// </summary>
    /// <param name="name">The name of the server.</param>
    /// <param name="error">Why it fails, or <see langword="null" /> for no reason.</param>
    /// <param name="isBroken">Whether it fails.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession FailServer(string name, string? error = null, bool isBroken = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        if (isBroken)
        {
            broken[name] = error;
        }
        else
        {
            broken.TryRemove(name, out _);
        }

        return this;
    }

    /// <summary>
    /// Scripts a prompt that never finishes by itself, to try cancellation and interruptions: it ends when it is cancelled or interrupted, or when the session is disposed of; <see cref="Finish" /> waits for it.
    /// </summary>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession Hang()
        => Enqueue((_, cancellation) => Hanging(cancellation));

    /// <summary>
    /// Sets how prompts are answered once the scripted answers are used up, from the prompt. Without it, a prompt that has no scripted answer fails with an <see cref="InvalidOperationException" /> that shows the prompt, so a test cannot pass by accident.
    /// </summary>
    /// <param name="answer">Gives the events for a prompt.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession ReplyWith(Func<FakePrompt, IEnumerable<PromptEvent>> answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return AnswerWith((prompt, ending) => Played(answer(prompt), ending));
    }

    /// <summary>
    /// Sets how prompts are answered once the scripted answers are used up, with answers that take time and end when the prompt is interrupted or cancelled.
    /// </summary>
    /// <param name="answer">Gives the events for a prompt.</param>
    /// <returns>This session, for chaining.</returns>
    internal FakePromptSession AnswerWith(Func<FakePrompt, CancellationToken, IAsyncEnumerable<PromptEvent>> answer)
    {
        lock (gate)
        {
            responder = answer;
        }

        return this;
    }

    /// <summary>
    /// Calls a tool of the application's (<see cref="IPromptSessionTransientConfiguration.Tools" />) as the AI would, at any time: the arguments are checked and read the same way, the handler runs where the tool wants it, an exception becomes a failed result, and the session reports the call, what the tool puts out and the result. An interrupt of the prompt that runs cancels it.
    /// </summary>
    /// <param name="name">The name of the tool.</param>
    /// <param name="arguments">The arguments, as the text of a JSON object.</param>
    /// <param name="cancellation">Cancels the call, as the AI's tool can.</param>
    /// <returns>What the AI gets: the text, with text files in it, and the images.</returns>
    /// <exception cref="ArgumentException">The session has no such tool, or the arguments are not a JSON object.</exception>
    /// <exception cref="PromptException">The session is closed.</exception>
    public async Task<PromptToolResult> CallTool(string name, string arguments = "{}", CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(IsDisposed);
        PromptTool tool = settings.Tools.FirstOrDefault(tool => tool.Name == name) ?? throw new ArgumentException($"The session has no tool named '{name}'.", nameof(name));
        JsonElement given = Arguments(arguments);
        string id;
        IPromptPlace? place;
        using CancellationTokenSource call = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        CancellationTokenRegistration interrupted = default;

        lock (gate)
        {
            id = $"call-{++calls}";
            place = running?.Place;

            if (turnInterrupt is { IsCancellationRequested: false } source)
            {
                interrupted = source.Token.Register(call.Cancel);
            }
        }

        await using (interrupted)
        {
            Happened(new PromptToolCallEvent { Id = id, Server = "liveai", Name = name, Input = given });
            PromptToolResult result;

            using (LiveOutput live = new(time, text => Happened(new PromptToolOutputEvent { CallId = id, Text = text })))
            {
                live.Open();
                (given, PromptToolResult? refusal) = runner.Read(tool, given);

                try
                {
                    PromptToolCall made = new() { Arguments = given, Output = live, CallId = () => id };
                    result = refusal ?? await Task.Run(() => ToolCallScope.Run(place, () => runner.Run(tool, made, Engine.Accepts("image/png"), call.Token), () => id, call.Token), CancellationToken.None).WaitAsync(call.Token);
                }
                catch (Exception exception)
                {
                    result = runner.Fail(exception, call.Token);
                }
            }

            Happened(new PromptToolResultEvent { Id = id, Output = result.Text, IsError = result.IsError });
            return result;
        }
    }

    /// <summary>
    /// Reports text that a background task, or a tool of the script, puts out while it runs.
    /// </summary>
    /// <param name="written">The text and whose it is.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession WriteOutput(PromptToolOutputEvent written)
    {
        ArgumentNullException.ThrowIfNull(written);
        PromptException.ThrowIfClosed(IsDisposed);

        if (IsReported(written))
        {
            output.Publish(written);
        }

        return this;
    }

    /// <summary>
    /// Reports the end of a background task, as a session does when a command or a helper of the AI ends, which the fake runs none of. With <see cref="IPromptSessionConfiguration.IsTaskFollowUpAllowed" /> on, the ends that the AI was not told of, but for tasks that were stopped, are also given to it as input once the session is waiting, which starts a prompt; an interrupt drops those from before it.
    /// </summary>
    /// <param name="ended">The task that ended.</param>
    /// <returns>This session, for chaining.</returns>
    public FakePromptSession EndTask(PromptTaskEvent ended)
    {
        ArgumentNullException.ThrowIfNull(ended);
        PromptException.ThrowIfClosed(IsDisposed);
        output.Publish(ended);

        lock (gate)
        {
            if (ended.Outcome != PromptTaskOutcome.Stopped)
            {
                this.ended.Add(ended);
            }

            if (state == PromptSessionState.Waiting && TaskResults() is { } results)
            {
                Queue(results);
            }
        }

        return this;
    }

    /// <inheritdoc />
    public IDisposable Watch(Action<PromptEvent> watcher)
        => output.Watch(watcher);

    /// <inheritdoc />
    public Task Delivered(CancellationToken cancellation = default)
        => output.Delivered(cancellation);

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
    /// <remarks>To try this, load a session from a <see cref="FakePrompter" /> again that was disposed of while it worked.</remarks>
    public IPromptWork Continue(PromptRequestOptions? options = null)
    {
        PromptException.ThrowIfClosed(IsClosing);
        PromptUnfinishedWork cut = Unfinished ?? throw new PromptException(PromptFailureKind.WrongState, "The session has no work that was cut off.", "nothing_unfinished");
        PromptRequestOptions given = options ?? new();
        return Start(cut.Input, given with { Notes = ["The application ended while you were working on this input, which is given to you again.", .. given.Notes] });
    }

    /// <inheritdoc />
    public Task Send(string input, PromptSendOptions? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        foreach (string note in options?.Notes ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(note);
        }

        CheckFiles(input, options?.Attachments ?? []);

        if (cancellation.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellation);
        }

        Deliver(new Queued(input, options?.Attachments ?? [], null, null, options?.Notes ?? []) { Model = options?.Model, Effort = options?.Effort });
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<bool> Interrupt(CancellationToken cancellation = default)
    {
        CancellationTokenSource? source;

        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed);
            source = turnInterrupt;

            if (source is null)
            {
                return false;
            }

            turnInterrupted = true;
            ended.Clear();
        }

        try
        {
            await source.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    /// <remarks>A prompt of the fake ends at once, so the deadline is only checked.</remarks>
    public async Task Stop(TimeSpan? deadline = null, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(deadline ?? TimeSpan.Zero, TimeSpan.Zero, nameof(deadline));
        ToolCallScope.Waits();
        CancellationTokenSource stopped;

        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed);
            halts++;
            stopped = stopping;
            stopping = new();
            ended.Clear();

            foreach (Queued dropped in queued.Concat(later))
            {
                dropped.Fail(PromptException.Interrupted(null));
            }

            queued.Clear();
            later.Clear();
        }

        try
        {
            await stopped.CancelAsync();
            await Interrupt(cancellation);
            await Idle(cancellation);
            await forks.Ended(cancellation);
        }
        finally
        {
            lock (gate)
            {
                if (--halts == 0 && state != PromptSessionState.Responding)
                {
                    queued.AddRange(later);
                    later.Clear();
                    Go();
                }
            }
        }

        await output.Delivered(cancellation);
    }

    /// <inheritdoc />
    /// <remarks>The fake only remembers the folder, which <see cref="SharedFolders" /> tells.</remarks>
    public IDisposable GrantReadAccess(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed);
            string full = Path.GetFullPath(folder);
            SharedFolder given = new(this, Directory.Exists(full) ? full : throw new PromptException(PromptFailureKind.NotFound, $"The folder '{folder}' does not exist.", "folder_missing"));
            shared.Add(given);
            return given;
        }
    }

    /// <inheritdoc />
    /// <remarks>The fake branches from the prompts it has recorded.</remarks>
    public async Task<IPromptSession> Fork(PromptForkOptions? options = null, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(IsClosing);
        string? workspace = Workspaced(options?.WorkspacePath);
        PromptSessionFolders? own = folderRules.Check(options?.TempFolder, options?.SessionStorageFolder, [.. new[] { givenWorkspace ? WorkspacePath : null, workspace, settings.TempFolder, settings.SessionStorageFolder }.OfType<string>()]);
        CheckFree(own?.Temp);
        using IDisposable pending = forks.Begin();

        if (options?.SkipRunning == true)
        {
            cancellation.ThrowIfCancellationRequested();
            return Placed(Branch(options.At, workspace), own);
        }

        await TakeTurn(cancellation);

        try
        {
            return Placed(Branch(options?.At, workspace), own);
        }
        finally
        {
            turn.Release();
        }
    }

    private FakePromptSession Placed(FakePromptSession fork, PromptSessionFolders? own)
    {
        fork.Take(own);
        return fork;
    }

    // A temporary folder is for one session at a time.
    private void CheckFree(string? temp)
    {
        if (temp is not null && TempFolders.TryGetValue(temp, out FakePromptSession? holder) && !holder.IsDisposed)
        {
            throw new PromptException(PromptFailureKind.Configuration, $"The folder '{temp}' cannot be used for the session: another session uses it as its temporary folder.", "bad_folder");
        }
    }

    private void Take(PromptSessionFolders? folders)
    {
        CheckFree(folders?.Temp);

        if (folders?.Temp is { } temp)
        {
            TempFolders[temp] = this;
        }

        settings.UseFolders(folders);
    }

    private string? Workspaced(string? path)
    {
        string? workspace = path is null ? null : Path.GetFullPath(path);
        return workspace is null || Directory.Exists(workspace) ? workspace : throw PromptException.NoWorkspace(path);
    }

    private FakePromptSession Branch(PromptHistoryPoint? at, string? workspace)
    {
        FakePromptSession fork;

        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed);
            fork = Copy(new FakePromptSession(ApiKey, time, Provider) { Environment = Environment, Places = Places, TempFolders = TempFolders });

            if (at is { } point)
            {
                fork.Return(point);
            }

            if (workspace is not null)
            {
                fork.UseWorkspace(workspace);
            }
        }

        // Outside the lock: a prompter that keeps the branch takes its own, which it holds while it takes this one.
        Branched?.Invoke(fork);
        return fork;
    }

    /// <inheritdoc />
    public async Task Rewind(PromptHistoryPoint to, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(IsClosing);
        await TakeTurn(cancellation);

        try
        {
            Return(to);
        }
        finally
        {
            turn.Release();
        }

        await output.Delivered(cancellation);
    }

    /// <inheritdoc />
    /// <remarks>The conversation the fake recorded is kept. A workspace path is only checked to exist.</remarks>
    public async Task Move(string? workspacePath, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(IsClosing);
        string? workspace = Workspaced(workspacePath);
        if (workspace is not null)
        {
            CheckWorkspace(workspace);
        }

        await TakeTurn(cancellation);

        try
        {
            lock (gate)
            {
                WorkspacePath = workspace ?? DefaultWorkspace();
                givenWorkspace = workspace is not null;
            }
        }
        finally
        {
            turn.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>The fake only changes the provider, the model and the API key it reports; the conversation it recorded stays, and nothing is handed over.</remarks>
    public async Task Switch(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        PromptException.ThrowIfClosed(IsClosing);

        IProviderDefinition definition = definitions.Create(setup, Environment());

        lock (gate)
        {
            if (state != PromptSessionState.Waiting)
            {
                throw PromptException.Busy($"A session can only be moved while it is waiting, and it is {state.ToString().ToLowerInvariant()}.");
            }
        }

        await TakeTurn(cancellation);

        try
        {
            definition.Check();

            Enter(definition, setup, definition.TakenByHelper);
        }
        finally
        {
            turn.Release();
        }

        await output.Delivered(cancellation);
    }

    /// <inheritdoc />
    public async Task Compact(CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(IsClosing);
        await TakeTurn(cancellation);

        try
        {
            lock (gate)
            {
                compactions++;
            }
        }
        finally
        {
            turn.Release();
        }
    }

    /// <inheritdoc />
    public async Task<PromptContext> GetContext(CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(IsClosing);
        await TakeTurn(cancellation);

        try
        {
            return Context;
        }
        finally
        {
            turn.Release();
        }
    }

    /// <inheritdoc />
    public IAsyncEnumerable<PromptHistoryEntry> GetHistory(PromptHistoryPoint? before = null, CancellationToken cancellation = default)
    {
        PromptException.ThrowIfClosed(IsDisposed);
        return ReadHistory(before, cancellation);
    }

    /// <inheritdoc />
    public void Dispose()
        => _ = Close();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
        => await Close();

    /// <inheritdoc />
    public async Task Finish(CancellationToken cancellation = default)
    {
        ToolCallScope.Waits();

        lock (gate)
        {
            ending = true;
        }

        await Idle(cancellation);
        await forks.Ended(cancellation);
        await turn.WaitAsync(cancellation);
        turn.Release();
        await output.Delivered(cancellation);
        cancellation.ThrowIfCancellationRequested();
        await Close();
    }

    /// <summary>
    /// Opens the session again after it was closed.
    /// </summary>
    /// <param name="apiKey">The API key it runs with now.</param>
    /// <returns>The session, with what is stored of it.</returns>
    internal FakePromptSession Resume(string? apiKey)
    {
        lock (gate)
        {
            FakePromptSession resumed = Copy(new(apiKey, time, Provider) { Id = Id, Environment = Environment, Places = Places, TempFolders = TempFolders, unfinished = noted, noted = noted });

            // What the application plugged into the session object is not stored with a session.
            resumed.Transient.Tools.Clear();
            resumed.Transient.McpServers.Clear();
            resumed.Transient.Asker = null;
            resumed.Transient.Search = null;
            resumed.Transient.ImageGeneration = null;
            resumed.Transient.ApplicationInstructions = null;
            resumed.Transient.IsDetailReported = true;
            return resumed;
        }
    }

    /// <summary>
    /// Runs the session on a setup from now, as a move to another provider or account where it is for one.
    /// </summary>
    /// <param name="definition">The provider of the setup.</param>
    /// <param name="setup">The setup.</param>
    /// <param name="taken">What comes from the environment.</param>
    internal void Enter(IProviderDefinition definition, PromptSetup setup, PromptEnvironmentParts taken)
    {
        lock (gate)
        {
            if (definition.Provider != Provider || !setup.HasAccountOf(Setup))
            {
                part = exchanges.LastOrDefault() is not { } last ? 0 : last.Provider == definition.Provider && setup.HasAccountOf(last.Setup) ? last.Part : last.Part + 1;
            }

            Adopt(definition, setup, taken);
        }
    }

    // As a wait for the turn of the real session, which closing the session ends.
    private async Task TakeTurn(CancellationToken cancellation)
    {
        PromptException.ThrowIfClosed(IsDisposed);
        ToolCallScope.Waits();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token);
        await turn.WaitAsync(linked.Token).Reported(closing.Token, cancellation);

        if (IsDisposed)
        {
            turn.Release();
            throw PromptException.Closed();
        }
    }

    private async Task Idle(CancellationToken cancellation = default)
    {
        while (true)
        {
            Task waiting;

            lock (gate)
            {
                if (state == PromptSessionState.Waiting)
                {
                    return;
                }

                waiting = idle.Task;
            }

            await waiting.WaitAsync(cancellation);
        }
    }

    private async Task End()
    {
        await forks.Ended();
        await Idle();
        await turn.WaitAsync();
        turn.Release();
        await pumping.ContinueWith(static _ => { }, CancellationToken.None);
        output.Complete();
        await ClearStorage();
        closed.TrySetResult();
    }

    private async Task ClearStorage()
    {
        foreach (IStore store in isBorrowing ? [] : new[] { sessionStore, tempStore })
        {
            foreach (StoreEntry entry in await store.List(string.Empty).ToListAsync())
            {
                await store.Delete(entry.Path);
            }
        }
    }

    /// <summary>
    /// Takes what the session is opened with.
    /// </summary>
    /// <param name="options">The options, or <see langword="null" /> for none.</param>
    internal void Open(PromptSessionOptions? options)
    {
        PromptSessionOptions given = options ?? new();
        UseFolders(given.TempFolder, given.SessionStorageFolder);
        Apply(given with { TempFolder = null, SessionStorageFolder = null });
    }

    /// <summary>
    /// Refuses a workspace that the chosen folders of the session do not stay apart from.
    /// </summary>
    /// <param name="workspace">The full path of the folder.</param>
    internal void CheckWorkspace(string workspace)
    {
        if (settings.TempFolder is not null || settings.SessionStorageFolder is not null)
        {
            folderRules.CheckWorkspace(new PromptSessionFolders(settings.TempFolder, settings.SessionStorageFolder), workspace);
        }
    }

    /// <summary>
    /// Sets the folder the session works in.
    /// </summary>
    /// <param name="workspace">The folder, or <see langword="null" /> for one the library would make.</param>
    internal void UseWorkspace(string? workspace)
    {
        lock (gate)
        {
            WorkspacePath = workspace ?? DefaultWorkspace();
            givenWorkspace = workspace is not null;
        }
    }

    // The fake makes no files, so the folders are only checked and noted.
    private void UseFolders(string? temp, string? sessionStorage)
        => Take(folderRules.Check(temp, sessionStorage, givenWorkspace ? [WorkspacePath!] : []));

    private JsonElement Arguments(string text)
    {
        try
        {
            return JsonElement.Parse(text) is { ValueKind: JsonValueKind.Object } given ? given : throw new ArgumentException("The arguments have to be a JSON object.", "arguments");
        }
        catch (JsonException exception)
        {
            throw new ArgumentException($"The arguments are not JSON: {exception.Message}", "arguments", exception);
        }
    }

    private bool IsReported(PromptEvent happened)
        => !happened.IsDetail || (isDetailed ?? settings.IsDetailReported);

    // What a tool says of the servers when it starts on a prompt.
    private IReadOnlyList<PromptServerEvent> TakeServers()
    {
        IReadOnlyDictionary<string, PromptMcpServer> given = settings.Snapshot().McpServers;
        return [.. given.Keys.Select(name => broken.TryGetValue(name, out string? error) ? new PromptServerEvent { Name = name, State = PromptServerState.Failed, Error = error } : new PromptServerEvent { Name = name, State = PromptServerState.Connected }).Where(happened => servers.Take(given, happened))];
    }

    // Reports what belongs to the prompt that runs, if one does. The history has it too, but for live output.
    private void Happened(PromptEvent happened)
    {
        PromptRun? run;

        lock (gate)
        {
            run = running?.Run;

            if (happened is not PromptToolOutputEvent)
            {
                running?.Events.Add(happened);
            }
        }

        if (!IsReported(happened))
        {
            return;
        }

        if (run is null)
        {
            output.Publish(happened);
        }
        else
        {
            Publish(happened, run);
        }
    }

    private PromptFailure Described(Exception exception)
        => (exception as PromptException)?.Failure ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = exception.Message };

    private string DefaultWorkspace()
        => Path.Combine(Path.GetTempPath(), $"markwardt.liveai-fake-{Id}");

    private FakePromptSession Copy(FakePromptSession copy)
    {
        PromptSessionSettingsSnapshot snapshot = settings.Snapshot();
        copy.responder = responder;
        copy.Branched = Branched;
        copy.Setup = Setup;
        copy.FromEnvironment = FromEnvironment;
        copy.UseWorkspace(givenWorkspace ? WorkspacePath : null);
        copy.ReadsSteeredInput = ReadsSteeredInput;
        copy.context = context;
        copy.part = part;
        copy.lastPrompted = lastPrompted;

        foreach ((string name, string? error) in broken)
        {
            copy.broken[name] = error;
        }

        snapshot.CopyTo(copy.settings);

        foreach (Script script in scripts)
        {
            copy.scripts.Enqueue(script);
        }

        copy.exchanges.AddRange(exchanges.Where(exchange => exchange.IsFinished));
        return copy;
    }

    private async IAsyncEnumerable<PromptHistoryEntry> ReadHistory(PromptHistoryPoint? before, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        List<PromptHistoryEntry> entries;

        lock (gate)
        {
            entries = [.. Entries().Select(entry => entry.Entry).Where(entry => entry.Point.IsBefore(before))];
        }

        entries.Reverse();

        await foreach (PromptHistoryEntry entry in entries.ToAsyncEnumerable().WithCancellation(cancellation))
        {
            yield return entry;
        }
    }

    // What the conversation holds, oldest first, with the number of the exchange each entry belongs to. The caller holds the lock.
    private IEnumerable<(PromptHistoryEntry Entry, int Turn)> Entries()
    {
        long position = 0;

        for (int index = 0; index < exchanges.Count; index++)
        {
            Exchange exchange = exchanges[index];

            foreach (PromptEvent said in exchange.Events.Where(said => said is PromptInputEvent or PromptMessageEvent or PromptToolCallEvent or PromptToolResultEvent).Prepend(new PromptInputEvent { Text = exchange.Prompt.Text }))
            {
                yield return (new PromptHistoryEntry { Event = said, Time = exchange.Prompt.Time, Point = new PromptHistoryPoint(position++, 0, exchange.Part) }, index);
            }
        }
    }

    // Takes the conversation back to the end of the exchange of an entry, on the provider it ran on.
    private void Return(PromptHistoryPoint point)
    {
        lock (gate)
        {
            int index = Entries().Where(entry => entry.Entry.Point == point).Select(entry => (int?)entry.Turn).FirstOrDefault() ?? throw new PromptException(PromptFailureKind.NotFound, "The conversation has no exchange at that entry.", "point_missing");
            Exchange last = exchanges[index];
            IProviderDefinition definition = definitions.Create(last.Setup, Environment());

            if ((last.Provider != Provider || !last.Setup.HasAccountOf(Setup)) && definition.Missing(last.FromEnvironment) is { } missing)
            {
                throw new PromptException(missing);
            }

            exchanges.RemoveRange(index + 1, exchanges.Count - index - 1);

            if (last.Part != part)
            {
                part = last.Part;
                Adopt(definition, last.Setup, last.FromEnvironment);
            }
        }
    }

    // Makes a setup what the session runs on from now. The caller holds the lock.
    private void Adopt(IProviderDefinition definition, PromptSetup setup, PromptEnvironmentParts taken)
    {
        if (definition.Provider != Provider)
        {
            model = null;

            if (settings.Model.Name is not null)
            {
                settings.Model = settings.Model.Capability;
            }

            if (settings.Effort.Level is not null)
            {
                settings.Effort = settings.Effort.Effort ?? PromptEffort.High;
            }
        }

        Provider = definition.Provider;
        Setup = setup;
        FromEnvironment = taken;
        ApiKey = definition.KeyWith(taken);
    }

    private FakePromptSession Enqueue(Script script)
    {
        lock (gate)
        {
            scripts.Enqueue(script);
        }

        return this;
    }

    private Task Close()
    {
        lock (gate)
        {
            disposed = true;

            foreach (Queued request in queued.Concat(later))
            {
                request.Turn?.TrySetException(PromptException.Closed());
            }
        }

        settings.Close();
        closing.Cancel();

        lock (gate)
        {
            return finishing ??= End();
        }
    }

    private async IAsyncEnumerable<PromptEvent> Failing(Exception failure)
    {
        await Task.Yield();
        throw failure;
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    private async IAsyncEnumerable<PromptEvent> Hanging([EnumeratorCancellation] CancellationToken cancellation)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellation);
        yield break;
    }

    private delegate IAsyncEnumerable<PromptEvent> Script(FakePrompt prompt, CancellationToken cancellation);

    /// <summary>
    /// Runs the request as the main conversation's response, with the session responding to it meanwhile.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The events of the prompt.</returns>
    /// <exception cref="PromptException">The session is not waiting.</exception>
    private IAsyncEnumerable<PromptEvent> Direct(PromptRun run, CancellationToken cancellation = default)
    {
        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed || ending);

            if (halts > 0)
            {
                throw PromptException.Busy("The session is being stopped. Wait for it, or ask in another mode.");
            }

            if (state != PromptSessionState.Waiting)
            {
                throw PromptException.Busy($"A request can only be asked directly while the session is waiting, and it is {state.ToString().ToLowerInvariant()}. Wait for it, or ask in another mode.");
            }

            // What cannot be asked must not leave its notes for the next input.
            Check(run);
            notes.AddRange(run.Notes);

            Enter(PromptSessionState.Responding);
        }

        return Respond(run, Task.CompletedTask, cancellation);
    }

    // As a direct request, once its turn has come.
    private IAsyncEnumerable<PromptEvent> Ask(PromptRun run, CancellationToken cancellation = default)
    {
        TaskCompletionSource begun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Queued request = new(run.Text, [], null, null, run.Notes) { Turn = begun };

        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed || ending);
            Check(run);

            if (state == PromptSessionState.Responding || halts > 0)
            {
                later.Add(request);
            }
            else
            {
                queued.Add(request);
                Go();
            }
        }

        return Respond(run, Begun(request, begun.Task, cancellation), cancellation);
    }

    private async Task Begun(Queued request, Task begun, CancellationToken cancellation)
    {
        using CancellationTokenRegistration leaving = cancellation.Register(() =>
        {
            lock (gate)
            {
                if (queued.Remove(request) || later.Remove(request))
                {
                    request.Turn!.TrySetCanceled(cancellation);
                }
            }
        });
        await begun;
    }

    private void Check(PromptRun run)
    {
        CheckSchema(run.Schema);
        CheckFiles(run.Text, run.Attachments);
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
                        Publish(new PromptFailureEvent { Failure = Described(told), Exception = told }, run);
                    }

                    if (told == exception)
                    {
                        throw;
                    }

                    throw told;
                }

                PromptEvent happened = Stamped(events.Current, run.Id);
                output.Publish(happened);
                yield return happened;
            }
        }
        finally
        {
            lock (gate)
            {
                Enter(PromptSessionState.Waiting);

                if (halts == 0)
                {
                    queued.AddRange(later);
                    later.Clear();

                    if (TaskResults() is { } results)
                    {
                        queued.Add(results);
                    }

                    Go();
                }
            }
        }
    }

    /// <summary>
    /// Mixes the request into the work, taking it into the running prompt or the next one, and answers it with what that prompt's script says last.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>One message with the answer.</returns>
    /// <exception cref="PromptException">The session is responding.</exception>
    private IAsyncEnumerable<PromptEvent> Mixed(PromptRun run, CancellationToken cancellation = default)
    {
        Check(run);
        TaskCompletionSource<string> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Deliver(new Queued(run.Text, run.Attachments, run.Schema, completion, run.Notes));
        return Answered(run, completion.Task, cancellation);
    }

    private async IAsyncEnumerable<PromptEvent> Answered(PromptRun run, Task<string> answer, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        yield return new PromptMessageEvent { Text = await answer.WaitAsync(cancellation), Work = run.Id };
    }

    // The call of the tool that answers a request which is mixed into the work, as a session shows it.
    private void Responded(Queued item, string answer, PromptRun run)
    {
        string request = $"r{Guid.NewGuid():N}"[..13];
        JsonNode? given = item.Schema is null ? JsonValue.Create(answer) : JsonNode.Parse(answer);
        JsonElement input = JsonElement.Parse(new JsonObject { ["request_id"] = request, ["answer"] = given }.ToJsonString());

        foreach (PromptEvent happened in (PromptEvent[])[new PromptToolCallEvent { Id = $"respond-{request}", Server = "liveai", Name = LibraryToolNames.Respond, Input = input }, new PromptToolResultEvent { Id = $"respond-{request}", Output = "Recorded." }])
        {
            if (IsReported(happened))
            {
                Publish(happened, run);
            }
        }
    }

    // A script may take its time over an event, which a stop does not wait for, so it is asked for each on another thread.
    private async IAsyncEnumerable<PromptEvent> Played(IEnumerable<PromptEvent> script, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        IEnumerator<PromptEvent> events = script.GetEnumerator();
        Task<bool> next = Task.FromResult(false);

        try
        {
            while (await (next = Task.Run(events.MoveNext, CancellationToken.None)).WaitAsync(cancellation))
            {
                yield return events.Current;
            }
        }
        finally
        {
            // One that is still busy is left to end by itself.
            if (next.IsCompleted)
            {
                events.Dispose();
            }
            else
            {
                _ = next.ContinueWith(_ => events.Dispose(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
        }
    }

    /// <summary>
    /// Runs the request in a copy of the session that is thrown away, so this one is not touched.
    /// </summary>
    /// <param name="run">The request.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The events of the copy's prompt.</returns>
    private IAsyncEnumerable<PromptEvent> Forked(PromptRun run, CancellationToken cancellation = default)
    {
        Check(run);

        lock (gate)
        {
            return Apart(run, Copy(new FakePromptSession(ApiKey, time, Provider, this) { Environment = Environment, Places = Places, IsTemporary = true }), forks.Begin(), stopping.Token, cancellation);
        }
    }

    private async IAsyncEnumerable<PromptEvent> Apart(PromptRun run, FakePromptSession fork, IDisposable pending, CancellationToken stop, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        using IDisposable held = pending;
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, closing.Token, stop);

        try
        {
            await using IAsyncEnumerator<PromptEvent> events = fork.Direct(run with { Mode = PromptRequestMode.Direct }, linked.Token).GetAsyncEnumerator(linked.Token);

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
        finally
        {
            await fork.DisposeAsync();
        }
    }

    private void Deliver(Queued item)
    {
        lock (gate)
        {
            PromptException.ThrowIfClosed(disposed || ending);

            if (state == PromptSessionState.Responding || halts > 0)
            {
                later.Add(item.Completion is null || state != PromptSessionState.Responding ? item : throw PromptException.Busy("The session is responding to a request, which another one cannot be mixed into. Wait for it, or ask in a fork."));
                return;
            }

            if (item.HasModel && state == PromptSessionState.Working)
            {
                throw PromptException.Busy("The input joins the work the session is doing, which keeps its model and effort. Wait for it, or ask in another mode.");
            }

            if (state == PromptSessionState.Working && running is { } work && ReadsSteeredInput && !(item.Attachments.Count > 0 && Engine.NeedsFiles))
            {
                work.Prompt.Take(item.Text, [.. notes, .. item.Notes], item.Attachments);
                work.Events.Add(new PromptInputEvent { Text = item.Text });
                notes.Clear();
                delivered.Add(item);
                return;
            }

            Queue(item);
        }
    }

    // The caller holds the lock.
    private void Queue(Queued item)
    {
        queued.Add(item);
        Go();
    }

    // Begins what waits, when nothing runs. The caller holds the lock.
    private void Go()
    {
        if (state == PromptSessionState.Waiting && queued.Count > 0 && !disposed && halts == 0 && !Grant())
        {
            Enter(PromptSessionState.Working);
            pumping = Task.Run(Pump, CancellationToken.None);
        }
    }

    // Lets the request whose turn it is run. The caller holds the lock.
    private bool Grant()
    {
        if (queued[0] is not { Turn: { } turn } request)
        {
            return false;
        }

        queued.RemoveAt(0);
        notes.AddRange(request.Notes);
        Enter(PromptSessionState.Responding);
        turn.TrySetResult();
        return true;
    }

    // The event a helper's event wraps belongs to the same piece of work.
    private PromptEvent Stamped(PromptEvent happened, string work)
        => happened is PromptHelperEvent helper ? helper with { Work = work, Happened = helper.Happened with { Work = work } } : happened with { Work = work };

    private void Publish(PromptEvent happened, PromptRun run)
    {
        PromptEvent told = Stamped(happened, run.Id);
        run.Aside?.Invoke(told);
        output.Publish(told);
    }

    // What the AI did not hear of the tasks that ended, as input, when the session is to go on with it. The caller holds the lock.
    private Queued? TaskResults()
    {
        if (disposed || ending || halts > 0 || IsTemporary || !settings.IsTaskFollowUpAllowed || ended.Count == 0)
        {
            return null;
        }

        string[] reports = [.. ended.Select(task => $"{task.Id} ({task.Description}) {Said(task)}.")];
        ended.Clear();
        return new Queued(string.Join("\n\n", ["This message was sent because a background task of yours ended without you hearing of it. The user did not type it.", .. reports]), [], null, null, []);
    }

    private string Said(PromptTaskEvent task)
        => task.Outcome switch
        {
            PromptTaskOutcome.Finished => task.ExitCode is { } code ? $"ended with exit code {code}" : "finished",
            PromptTaskOutcome.TimedOut => "timed out and was stopped",
            _ => "failed"
        };

    private void Enter(PromptSessionState next)
    {
        state = next;

        output.Publish(new PromptStateEvent { State = next });

        if (next == PromptSessionState.Waiting)
        {
            idle.TrySetResult();
        }
        else if (idle.Task.IsCompleted)
        {
            idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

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

                if (queued.Count == 0 || disposed || halts > 0)
                {
                    foreach (Queued dropped in queued)
                    {
                        dropped.Fail(disposed ? PromptException.Closed() : PromptException.Interrupted(null));
                    }

                    queued.Clear();
                    Enter(PromptSessionState.Waiting);
                    return;
                }

                if (Grant())
                {
                    return;
                }

                items = [queued[0]];

                // Input is given together, but only as many files as one prompt can have.
                foreach (Queued next in queued.Skip(1))
                {
                    if (!items[0].CanJoin || !next.CanJoin || !((IReadOnlyList<PromptAttachment>)[.. items.SelectMany(item => item.Attachments), .. next.Attachments]).FitPrompt)
                    {
                        break;
                    }

                    items.Add(next);
                }

                queued.RemoveRange(0, items.Count);
                standing.Clear();
                standing.UnionWith(queued);
                notes.AddRange(items.SelectMany(item => item.Notes));
                delivered.Clear();
                delivered.AddRange(items);
            }

            List<PromptEvent> produced = [];
            Exception? failure = null;
            PromptRun run = new() { Text = string.Join("\n\n", items.Select(item => item.Text)), Attachments = [.. items.SelectMany(item => item.Attachments)], Schema = items.Select(item => item.Schema).FirstOrDefault(schema => schema is not null), Mode = PromptRequestMode.Mixed, Model = items[0].Model, Effort = items[0].Effort };

            try
            {
                await foreach (PromptEvent next in Turn(run, closing.Token))
                {
                    produced.Add(next);
                    output.Publish(Stamped(next, run.Id));
                }
            }
            catch (OperationCanceledException exception)
            {
                failure = PromptException.Closed(exception);
            }
            catch (Exception exception)
            {
                failure = exception.Reported(closing.IsCancellationRequested);

                if (failure is not PromptException { Failure.Kind: PromptFailureKind.Disposed })
                {
                    Publish(new PromptFailureEvent { Failure = Described(failure), Exception = failure }, run);
                }
            }

            string written = string.Join("\n\n", produced.OfType<PromptMessageEvent>().Select(message => message.Text));
            failure = failure is PromptException failed ? failed.With(written) : failure;

            if (produced.OfType<PromptInterruptedEvent>().Any())
            {
                failure = PromptException.Interrupted(written.Length > 0 ? written : null);
            }

            string? answer = produced.OfType<PromptMessageEvent>().LastOrDefault()?.Text;
            List<Queued> answered;

            lock (gate)
            {
                answered = [.. delivered];
                delivered.Clear();
            }

            foreach (Queued item in answered.Where(item => item.Completion is not null))
            {
                if (failure is not null)
                {
                    item.Completion!.TrySetException(failure);
                }
                else if (answer is not null && item.Schema is { } schema && schemas.Read(schema, answer) is { Problem: { } problem })
                {
                    item.Completion!.TrySetException(PromptException.BadOutput($"The answer does not follow the schema: {problem}", answer));
                }
                else if (answer is not null)
                {
                    Responded(item, answer, run);
                    item.Completion!.TrySetResult(item.Schema is { } followed ? schemas.Read(followed, answer).Answer : answer);
                }
                else
                {
                    item.Completion!.TrySetException(PromptException.BadOutput("The AI finished its work without answering the request."));
                }
            }
        }
    }

    private async IAsyncEnumerable<PromptEvent> Turn(PromptRun run, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        await TakeTurn(cancellation);
        using CancellationTokenSource interruption = new();
        Exchange? exchange = null;
        bool succeeded = false;
        bool isStopped;

        lock (gate)
        {
            turnInterrupt = interruption;
            turnInterrupted = false;
            unfinished = null;
            noted = new PromptUnfinishedWork { Input = run.Text, Started = time.GetUtcNow() };
            isStopped = halts > 0;
        }

        try
        {
            using CancellationTokenSource ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation, interruption.Token, closing.Token);
            using IPromptPlace? place = Places(Setup)?.Enter(ahead => Publish(new PromptWaitingEvent { Ahead = ahead }, run));

            try
            {
                await (place?.Ready ?? Task.CompletedTask).WaitAsync(ending.Token);
            }
            catch (OperationCanceledException) when (interruption.IsCancellationRequested && !cancellation.IsCancellationRequested && !closing.IsCancellationRequested)
            {
                isStopped = true;
            }

            if (isStopped)
            {
                yield return new PromptInterruptedEvent();
                yield break;
            }

            exchange = Begin(run, place);
            bool interrupted = false;

            foreach (PromptServerEvent happened in TakeServers())
            {
                yield return happened;
            }

            IPromptDraft draft = new PromptDraft();
            await using IAsyncEnumerator<PromptEvent> events = Answer(exchange.Prompt)(exchange.Prompt, ending.Token).GetAsyncEnumerator(ending.Token);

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
                catch (OperationCanceledException) when (interruption.IsCancellationRequested && !cancellation.IsCancellationRequested && !closing.IsCancellationRequested)
                {
                    interrupted = true;
                    break;
                }
                catch (Exception exception) when (draft.Text is not null)
                {
                    broken = ExceptionDispatchInfo.Capture(exception);
                }

                if (broken is not null)
                {
                    yield return new PromptMessageEvent { Text = draft.Text! };
                    broken.Throw();
                }

                Count(exchange, events.Current);
                draft.Take(events.Current);

                if (IsReported(events.Current))
                {
                    yield return events.Current;
                }
            }

            if (interrupted || TurnInterrupted)
            {
                if (draft.Text is { } cut)
                {
                    yield return new PromptMessageEvent { Text = cut };
                }

                yield return new PromptInterruptedEvent();
            }
            else if (run.Schema is { } asked && run.Mode != PromptRequestMode.Mixed)
            {
                string? answer = exchange.Events.OfType<PromptMessageEvent>().LastOrDefault()?.Text;

                // A scripted AI cannot be asked to correct its answer, so a wrong one fails at once.
                if (schemas.Read(asked, answer).Problem is { } problem)
                {
                    throw PromptException.BadOutput(answer is null ? "The AI wrote no structured output." : $"The AI's structured output does not follow the schema:\n{problem}", answer);
                }
            }

            succeeded = true;
        }
        finally
        {
            lock (gate)
            {
                turnInterrupt = null;
                running = null;
                lastPrompted = time.GetUtcNow();
                noted = succeeded || !closing.IsCancellationRequested ? null : noted;
                isDetailed = null;
                exchange?.IsFinished = true;
            }

            turn.Release();
        }
    }

    private void CheckSchema(JsonElement? schema)
    {
        if (schema is not { } given)
        {
            return;
        }

        if (!(given.ValueKind == JsonValueKind.Object && given.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String && type.GetString() == "object"))
        {
            throw new ArgumentException("The schema must describe a JSON object, which the AI tools require of structured output.", nameof(schema));
        }

        schemas.Check(given);
    }

    private void CheckFiles(string text, IReadOnlyList<PromptAttachment> files)
    {
        if (files.Count > 0)
        {
            _ = files.Prepare(text, Engine);
        }
    }

    private Exchange Begin(PromptRun run, IPromptPlace? place)
    {
        lock (gate)
        {
            // Input that came before the prompt started is part of it.
            List<Queued> joined = state == PromptSessionState.Working ? [.. queued.Where(item => item.CanJoin && item.Attachments.Count == 0 && !standing.Contains(item))] : [];
            queued.RemoveAll(item => joined.Any(taken => ReferenceEquals(taken, item)));
            delivered.AddRange(joined);
            notes.AddRange(joined.SelectMany(item => item.Notes));
            PromptModelTarget target = run.Model ?? settings.Model;
            PromptEffortTarget effort = run.Effort ?? settings.Effort;
            string name = target.Name is null ? $"Fake {target.Capability}" : target.ToString();
            PromptRunning found = new() { Provider = Provider, ModelId = name, ModelName = name, Effort = effort.Level ?? $"{effort.Effort}".ToLowerInvariant() };

            if (found != model)
            {
                model = found;
                Publish(new PromptModelEvent { Running = found }, run);
            }

            FakePrompt prompt = new()
            {
                Time = time.GetUtcNow(),
                Text = string.Join("\n\n", [run.Text, .. joined.Select(item => item.Text)]),
                Attachments = run.Attachments,
                Schema = run.Schema ?? joined.Select(item => item.Schema).FirstOrDefault(schema => schema is not null),
                Model = target,
                Effort = effort,
                Notes = [.. notes]
            };

            notes.Clear();
            running = new Exchange(prompt, run, place, part, Provider, Setup, FromEnvironment);
            exchanges.Add(running);
            isDetailed = settings.IsDetailReported;
            return running;
        }
    }

    private Script Answer(FakePrompt prompt)
    {
        lock (gate)
        {
            if (scripts.TryDequeue(out Script? script))
            {
                return script;
            }

            Func<FakePrompt, CancellationToken, IAsyncEnumerable<PromptEvent>>? answer = responder;
            return answer is not null ? new Script(answer) : (asked, _) => Failing(new InvalidOperationException($"The fake session has no answer scripted for the prompt '{asked.Text}'. Script one with Reply, Fail, Hang or ReplyWith."));
        }
    }

    private void Count(Exchange exchange, PromptEvent output)
    {
        lock (gate)
        {
            exchange.Events.Add(output);

            // A helper's is part of the session's total, and not of what the session itself used.
            if ((output is PromptHelperEvent helper ? helper.Happened : output) is PromptUsageEvent used)
            {
                usage = usage.Plus(used.Usage);
            }
        }
    }

    private sealed record Queued(string Text, IReadOnlyList<PromptAttachment> Attachments, JsonElement? Schema, TaskCompletionSource<string>? Completion, IReadOnlyList<string> Notes)
    {
        public PromptModelTarget? Model { get; init; }

        public PromptEffortTarget? Effort { get; init; }

        // Completes when the turn of a queued request has come, which runs itself then.
        public TaskCompletionSource? Turn { get; init; }

        public bool HasModel => Model is not null || Effort is not null;

        public bool CanJoin => !HasModel && Turn is null;

        public void Fail(Exception failure)
        {
            Completion?.TrySetException(failure);
            Turn?.TrySetException(failure);
        }
    }

    private sealed class Executor(FakePromptSession session) : IPromptExecutor
    {
        public IAsyncEnumerable<PromptEvent> Execute(PromptRun run, CancellationToken cancellation = default)
        {
            PromptException.ThrowIfClosed(session.IsClosing);

            return run.Mode switch
            {
                PromptRequestMode.Direct => session.Direct(run, cancellation),
                PromptRequestMode.Queued => session.Ask(run, cancellation),
                PromptRequestMode.Mixed => session.Mixed(run, cancellation),
                PromptRequestMode.Fork => session.Forked(run, cancellation),
                _ => throw new ArgumentOutOfRangeException(nameof(run))
            };
        }
    }

    // A prompt and what came of it, with what the session ran on then.
    private sealed class Exchange(FakePrompt prompt, PromptRun run, IPromptPlace? place, int part, PromptProvider provider, PromptSetup setup, PromptEnvironmentParts fromEnvironment)
    {
        public FakePrompt Prompt => prompt;

        public PromptRun Run => run;

        public IPromptPlace? Place => place;

        public int Part => part;

        public PromptProvider Provider => provider;

        public PromptSetup Setup => setup;

        public PromptEnvironmentParts FromEnvironment => fromEnvironment;

        public List<PromptEvent> Events { get; } = [];

        public bool IsFinished { get; set; }
    }

    private sealed class SharedFolder(FakePromptSession owner, string folder) : IDisposable
    {
        public string Folder => folder;

        public void Dispose()
        {
            lock (owner.gate)
            {
                owner.shared.Remove(this);
            }
        }
    }
}
