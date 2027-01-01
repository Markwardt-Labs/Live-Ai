namespace Markwardt.LiveAi;

/// <summary>
/// Codex, driven through <c>codex app-server</c>, which holds the conversation as a thread that every prompt is a turn of.
/// </summary>
/// <param name="command">The command that starts Codex.</param>
/// <param name="configFolder">The folder Codex keeps its state in, or <see langword="null" /> for <c>CODEX_HOME</c> or <c>.codex</c> in the user's home folder. It is also passed to the tool as <c>CODEX_HOME</c>, so the library and the tool look in the same place.</param>
internal sealed class CodexEngine(string command = "codex", string? configFolder = null) : IPromptEngine
{
    private readonly ITurnRunner turns = new TurnRunner();

    private readonly PromptNotices notices = new();

    private IPromptToolVersion? version;

    private readonly TimeSpan branchTimeout = TimeSpan.FromSeconds(60);

    // Codex is left with nothing of its own to work with, so that it does everything through the library's tools, as Claude Code does.
    private readonly string[] withheld = ["shell_tool", "unified_exec", "shell_snapshot", "multi_agent", "multi_agent_v2", "view_image", "image_generation", "apps", "plugins", "remote_plugin", "plugin_sharing", "hooks", "goals", "browser_use", "browser_use_external", "browser_use_full_cdp_access", "in_app_browser", "computer_use", "skill_search", "skill_mcp_dependency_install", "tool_suggest", "workspace_dependencies"];

    private readonly ResultLimit results = new();

    private readonly IStrictSchema strict = new StrictSchema();

    private readonly string[] access = ["-c", "tools.update_plan.enabled=false", "-c", "tools.experimental_request_user_input.enabled=false", "-c", "agents.enabled=false", "-c", "skills.include_instructions=false", "-c", "sandbox_mode=\"read-only\"", "-c", "approval_policy=\"never\""];

    private readonly ICodexHome homes = new CodexHome();

    private readonly ICodexWindows windowsKept = new CodexWindows();

    private readonly IConfinement confinement = new Confinement();

    private readonly UTF8Encoding utf8 = new(false);

    private readonly string home = configFolder ?? Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

    private readonly TimeSpan deleteTimeout = TimeSpan.FromSeconds(10);

    private volatile StrongBox<string?>? catalog;

    private ICodexConnectors? connectors;

    private volatile IReadOnlyList<string> connected = [];

    private string Sessions => Path.Combine(home, "sessions");

    /// <summary>
    /// Gets how long a read of the context window waits for the app server to report it, which it does by itself once a conversation has begun.
    /// </summary>
    internal TimeSpan ContextWait { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Gets how long a listing of the models waits for the tool before it gives none.
    /// </summary>
    internal TimeSpan ModelsTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets the variables of the application that Codex is not given.
    /// </summary>
    internal IToolVariables Variables { get; init; } = new CodexVariables();

    /// <summary>
    /// Gets the address the API is at, or <see langword="null" /> for the usual one.
    /// </summary>
    internal Uri? BaseUrl { get; init; }

    /// <summary>
    /// Gets the connectors of the account the AI may use, by identifier or name.
    /// </summary>
    internal IReadOnlyList<string> Connectors { get; init; } = [];

    /// <inheritdoc />
    public string Identifier => "Codex";

    /// <inheritdoc />
    public PromptProvider Provider => PromptProvider.Codex;

    /// <inheritdoc />
    public bool CanPersist => true;

    /// <inheritdoc />
    public bool KeepsInstructions => true;

    /// <inheritdoc />
    public bool ReadsReminders => false;

    /// <inheritdoc />
    public bool SchemaPerTurn => true;

    /// <inheritdoc />
    public bool NeedsFiles => true;

    /// <inheritdoc />
    public bool NativeSearch => true;

    /// <inheritdoc />
    public PromptToolSupport? Support { get; } = new() { Lowest = new(0, 147, 0), Tested = new(0, 180, 0) };

    /// <inheritdoc />
    public bool TestsThroughProcess => true;

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels { get; init; }

    /// <inheritdoc />
    public IReadOnlyList<PromptModel> FallbackModels { get; } = [.. new[] { "gpt-5.6-luna", "gpt-5.6-terra", "gpt-5.6-sol" }
        .Select(id => new PromptModel { Id = id, Name = id, AcceptsImages = true, CallsTools = true, Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "medium", "high"], "medium")] })];

    /// <inheritdoc />
    public Task<Version?> ReadVersion(bool fresh = false, CancellationToken cancellation = default)
        => (version ??= new PromptToolVersion(Identifier, () =>
        {
            ProcessStartInfo start = NewStart(Path.GetTempPath());
            start.ArgumentList.Add("--version");
            Configure(start, null);
            return start;
        })).Read(fresh, cancellation);

    /// <inheritdoc />
    public bool HasSession(string aiSessionId)
        => Directory.Exists(Sessions) && Directory.EnumerateFiles(Sessions, $"rollout-*-{aiSessionId}.jsonl", SearchOption.AllDirectories).Any();

    /// <inheritdoc />
    public string? FormatSchema(JsonElement schema)
        => strict.Format(schema);

    /// <inheritdoc />
    public ProcessStartInfo CreateStart(PromptEngineStart start)
        => throw new NotSupportedException($"{Identifier} is driven through its app server.");

    /// <inheritdoc />
    public ProcessStartInfo CreateAttachmentStart(PromptEngineStart start)
        => throw new NotSupportedException($"{Identifier} is driven through its app server.");

    /// <inheritdoc />
    public bool Accepts(string mediaType)
        => mediaType.IsImage();

    /// <inheritdoc />
    public string Frame(PromptInput input)
        => throw new NotSupportedException($"{Identifier} is driven through its app server.");

    /// <inheritdoc />
    public string Plain(PromptInput input)
        => throw new NotSupportedException($"{Identifier} is driven through its app server.");

    /// <inheritdoc />
    public IPromptProcess Attach(Process process, PromptEngineStart start)
        => new CodexProcess(this, process, start);

    /// <inheritdoc />
    /// <remarks>It writes the catalog of the models, which Codex may have to be asked for, and finds the connectors. Every start needs it.</remarks>
    public async Task Prepare(PromptEngineStart start, CancellationToken cancellation = default)
    {
        catalog = new StrongBox<string?>(await homes.WriteCatalog(home, command, Variables, cancellation));

        if (Connectors.Count > 0)
        {
            connected = await (connectors ??= new CodexConnectors(arguments =>
            {
                ProcessStartInfo asking = NewStart(Path.GetTempPath());

                foreach (string argument in arguments)
                {
                    asking.ArgumentList.Add(argument);
                }

                return asking;
            }, () => homes.Prepare(home))).Find(Connectors, cancellation);
        }
    }

    /// <inheritdoc />
    public ProcessStartInfo CreatePersistentStart(PromptEngineStart given)
    {
        ProcessStartInfo start = NewStart(given.WorkingFolder);

        foreach (string argument in (string[])["app-server", .. Isolated(), "-c", $"tool_output_token_limit={results.ToolUnits}", "-c", $"web_search=\"{(given.Search ? "live" : "disabled")}\"", .. given.IsUntrusted || given.IsSandboxed ? Untrusted(given.WorkingFolder) : [], .. Addressed()])
        {
            start.ArgumentList.Add(argument);
        }

        // The user's settings may register servers with tools of their own, and trusted folders whose settings apply.
        start.Environment["CODEX_HOME"] = homes.Prepare(home);

        if (given.IsUntrusted || given.IsSandboxed)
        {
            confinement.RefuseBareRepositories(start);
        }

        // Codex runs git in the workspace by itself, and git runs the programs a repository's settings name, which an AI that only writes files could set. Windows would not find a stand-in for git.exe, so there only a confined workspace is refused.
        if (given.IsUntrusted || !OperatingSystem.IsWindows())
        {
            confinement.BlockGit(start);
        }

        if (given.ApiKey is not null)
        {
            start.Environment["CODEX_API_KEY"] = given.ApiKey;
        }

        foreach (PromptEngineServer server in given.Servers)
        {
            if (server.BearerTokenVariable is { } variable && server.BearerToken is { } token)
            {
                start.Environment[variable] = token;
            }
        }

        return start;
    }

    /// <inheritdoc />
    public async Task<PromptBranch> Branch(PromptEngineStart source, PromptHistoryPoint? at, CancellationToken cancellation = default)
    {
        if (source.AiSessionId is not { } origin)
        {
            return new PromptBranch();
        }

        JsonObject parameters = new() { ["threadId"] = origin };

        if (at is not null)
        {
            parameters["lastTurnId"] = await TurnOf(Find(origin) ?? throw new PromptException(PromptFailureKind.NotFound, $"The Codex session {origin} to branch from was not found.", "conversation_missing"), at.Value.Position, cancellation);
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(branchTimeout);

        try
        {
            await foreach (string line in turns.Exchange(Identifier, AppServer(source.ApiKey), Requests("thread/fork", parameters), false, limit.Token))
            {
                (bool answered, string? error, string? id) = Forked(line);

                if (answered)
                {
                    return error is not null ? throw new PromptException(error) : new PromptBranch { AiSessionId = id ?? throw new PromptException("Codex did not report the session of the branch.") };
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new PromptException("Codex did not branch the session in time.");
        }

        throw new PromptException("Codex stopped before it branched the session.");
    }

    /// <inheritdoc />
    public async Task DeleteSession(string aiSessionId, CancellationToken cancellation = default)
    {
        // The folder of an account that was forgotten is not made again.
        if (!Directory.Exists(home) || (!Guid.TryParse(aiSessionId, out _) && Find(aiSessionId) is null))
        {
            return;
        }

        await DeleteThread(aiSessionId, cancellation);

        if (Find(aiSessionId) is { } path)
        {
            File.Delete(path);
            string root = Path.GetFullPath(Sessions);

            for (string? folder = Path.GetDirectoryName(path); folder is not null && Path.GetFullPath(folder).Length > root.Length && !Directory.EnumerateFileSystemEntries(folder).Any(); folder = Path.GetDirectoryName(folder))
            {
                Directory.Delete(folder);
            }
        }

        foreach ((string folder, string names) in ((string, string)[])[("shell_snapshots", $"{aiSessionId}.*"), ("thread-writer-locks", $"{aiSessionId}.lock")])
        {
            foreach (string state in (string[])[home, homes.Folder(home)])
            {
                foreach (string file in Directory.Exists(Path.Combine(state, folder)) ? Directory.GetFiles(Path.Combine(state, folder), names) : [])
                {
                    File.Delete(file);
                }
            }
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptHistoryEntry> ReadHistory(string aiSessionId, PromptHistoryPoint? before = null, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        string? path = Find(aiSessionId);

        if (path is null)
        {
            yield break;
        }

        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        await foreach ((long offset, string line) in new ReverseLineReader().Read(stream, before?.Position, cancellation))
        {
            IReadOnlyList<PromptHistoryEntry> entries = [.. Entries(line)];

            for (int index = entries.Count - 1; index >= 0; index--)
            {
                PromptHistoryPoint point = new(offset, index);

                if (point.IsBefore(before))
                {
                    yield return entries[index] with { Point = point };
                }
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<PromptEngineEvent> Parse(string line)
        => throw new NotSupportedException($"{Identifier} is driven through its app server.");

    /// <summary>
    /// Reads how much of the subscription is used, from the app server and without sending a prompt.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The limit windows, one or two depending on the plan.</returns>
    /// <exception cref="PromptException">The tool reported no limits (an API key has none), did not answer in time or could not be started.</exception>
    public Task<IReadOnlyList<PromptWindow>> GetWindows(CancellationToken cancellation = default)
        => new CodexLimits(command, configFolder, windowsKept, Variables, Addressed()).Read(cancellation);

    /// <summary>
    /// Lists the models Codex offers to the account it is signed in with, from <c>codex debug models</c>, with the reasoning efforts each one accepts. The models Codex hides, which are for its own use, are left out.
    /// </summary>
    /// <param name="apiKey">The API key the models are for, or <see langword="null" /> for the configured sign in.</param>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The models, or none when the tool could not be asked.</returns>
    public async Task<IReadOnlyList<PromptModel>> GetModels(string? apiKey = null, CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(ModelsTimeout);

        try
        {
            ProcessStartInfo start = NewStart(string.Empty);
            start.ArgumentList.Add("debug");
            start.ArgumentList.Add("models");
            Configure(start, apiKey);
            Address(start);
            List<string> lines = [];

            await foreach (string line in turns.Exchange(Identifier, start, [], true, limit.Token))
            {
                lines.Add(line);
            }

            using JsonDocument catalog = JsonDocument.Parse(string.Join('\n', lines));
            return [.. catalog.RootElement.GetProperty("models").EnumerateArray().Where(model => model.TryGetProperty("visibility", out JsonElement visibility) && visibility.GetString() == "list").Select(Read)];
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return [];
        }
        catch (Exception exception) when (exception is PromptException or JsonException or KeyNotFoundException or InvalidOperationException or InvalidDataException)
        {
            return [];
        }
    }

    /// <summary>
    /// Describes the smallest work that proves the tool works: the cheapest model Codex lists (the one it describes as fast, else the first) at its lowest effort, in a thread of the app server that is not stored.
    /// </summary>
    /// <param name="apiKey">The API key to run with, or <see langword="null" /> to use the configured sign in.</param>
    /// <param name="cancellation">Cancels the choice of the model.</param>
    /// <returns>What the process of the test is started for.</returns>
    public async Task<PromptEngineStart> CreateTest(string? apiKey, CancellationToken cancellation = default)
    {
        IReadOnlyList<PromptModel> models = await GetModels(apiKey, cancellation);
        PromptModel? cheapest = models.FirstOrDefault(model => model.Description?.Contains("fast", StringComparison.OrdinalIgnoreCase) == true) ?? models.FirstOrDefault();
        return new PromptEngineStart { Model = cheapest?.Id, Settings = cheapest?.Lowest() ?? [], WorkingFolder = Path.GetTempPath(), ApiKey = apiKey, Instructions = string.Empty, IsEphemeral = true };
    }

    private void Configure(ProcessStartInfo start, string? apiKey)
    {
        if (configFolder is not null)
        {
            start.Environment["CODEX_HOME"] = configFolder;
        }

        if (apiKey is not null)
        {
            start.Environment["CODEX_API_KEY"] = apiKey;
        }
    }

    private ProcessStartInfo NewStart(string workingDirectory)
    {
        ProcessStartInfo start = new(command) { WorkingDirectory = workingDirectory };
        Variables.Remove(start);
        return start;
    }

    // Given after the command, as Codex before 0.180 ignores a setting that comes ahead of it.
    private IReadOnlyList<string> Addressed()
        => BaseUrl is null ? [] : ["-c", $"openai_base_url={Toml(BaseUrl.AbsoluteUri.TrimEnd('/'))}"];

    private void Address(ProcessStartInfo start)
    {
        foreach (string argument in Addressed())
        {
            start.ArgumentList.Add(argument);
        }
    }

    private PromptModel Read(JsonElement model)
    {
        string[] efforts = model.TryGetProperty("supported_reasoning_levels", out JsonElement levels) && levels.ValueKind == JsonValueKind.Array ? [.. levels.EnumerateArray().Where(level => level.TryGetProperty("effort", out _)).Select(level => level.GetProperty("effort").GetString()).OfType<string>()] : [];
        string? preferred = model.TryGetProperty("default_reasoning_level", out JsonElement fallback) && fallback.ValueKind == JsonValueKind.String ? fallback.GetString() : null;

        return new PromptModel
        {
            Id = model.GetProperty("slug").GetString() ?? throw new InvalidDataException("A model has no name."),
            Name = model.TryGetProperty("display_name", out JsonElement name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null,
            Description = model.TryGetProperty("description", out JsonElement description) && description.ValueKind == JsonValueKind.String ? description.GetString() : null,
            AcceptsImages = model.TryGetProperty("input_modalities", out JsonElement inputs) && inputs.ValueKind == JsonValueKind.Array ? inputs.EnumerateArray().Any(input => input.GetString() == "image") : null,
            Settings = efforts.Length == 0 ? [] : [PromptModelSetting.Choose("effort", "Effort", efforts, preferred is not null && efforts.Contains(preferred) ? preferred : null)]
        };
    }

    private string? Find(string aiSessionId)
        => Directory.Exists(Sessions) ? Directory.EnumerateFiles(Sessions, $"rollout-*-{aiSessionId}.jsonl", SearchOption.AllDirectories).FirstOrDefault() : null;

    /// <summary>
    /// Reads what a notification of the app server reports about the items of a turn.
    /// </summary>
    /// <param name="method">The method of the notification.</param>
    /// <param name="values">The parameters of the notification.</param>
    /// <param name="turn">The turn that is running, whose items are the only ones read.</param>
    /// <returns>The events, which are none for a notification that is not of interest.</returns>
    internal IReadOnlyList<PromptEngineEvent> Read(string method, JsonElement values, string? turn)
    {
        try
        {
            if (values.TryGetProperty("turnId", out JsonElement owner) && owner.GetString() != turn)
            {
                return [];
            }

            switch (method)
            {
                case "error" when values.TryGetProperty("willRetry", out JsonElement retrying) && retrying.ValueKind == JsonValueKind.True:
                    return [Event(Retry(values))];
                case "model/rerouted" when values.TryGetProperty("toModel", out JsonElement toModel) && toModel.GetString() is { Length: > 0 } rerouted:
                    return [Event(new PromptModelChangedEvent { From = values.TryGetProperty("fromModel", out JsonElement fromModel) ? fromModel.GetString() : null, To = rerouted, Reason = values.TryGetProperty("reason", out JsonElement why) ? why.GetString() : null })];
                case "account/rateLimits/updated" when values.TryGetProperty("rateLimits", out JsonElement limits) && limits.ValueKind == JsonValueKind.Object:
                    IReadOnlyList<PromptWindow> windows = windowsKept.Update(limits);
                    return windows.Count == 0 ? [] : [Event(new PromptWindowsEvent { Windows = windows })];
                case "item/started" or "item/completed" when values.TryGetProperty("item", out JsonElement recorded) && ItemKind(recorded) == "userMessage" && recorded.TryGetProperty("clientId", out JsonElement client) && client.ValueKind == JsonValueKind.String:
                    return [new PromptEngineEvent { Kind = PromptEngineEventKind.Read, Text = client.GetString()! }];
                case "item/agentMessage/delta" when values.TryGetProperty("delta", out JsonElement delta) && delta.GetString() is { Length: > 0 } text:
                    return [Event(new PromptDeltaEvent { Text = text })];
                case "item/reasoning/summaryTextDelta" or "item/reasoning/textDelta" when values.TryGetProperty("delta", out JsonElement thought) && thought.GetString() is { Length: > 0 } reasoning:
                    return [Event(new PromptThinkingEvent { Text = reasoning })];
                case "item/reasoning/summaryPartAdded" when values.TryGetProperty("summaryIndex", out JsonElement part) && part.TryGetInt32(out int index) && index > 0:
                    return [Event(new PromptThinkingEvent { Text = "\n\n" })];
                case "item/started" when values.TryGetProperty("item", out JsonElement compacting) && ItemKind(compacting) == "contextCompaction":
                    return [Event(new PromptNoticeEvent { Text = notices.Compacting })];
                case "item/completed" when values.TryGetProperty("item", out JsonElement finished) && ItemKind(finished) == "agentMessage" && finished.TryGetProperty("text", out JsonElement reply) && !string.IsNullOrWhiteSpace(reply.GetString()):
                    return [new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = reply.GetString()! }];
                // What a search is for is only known when it ends.
                case "item/completed" when values.TryGetProperty("item", out JsonElement searched) && ItemKind(searched) == "webSearch":
                    string id = searched.GetProperty("id").GetString() ?? string.Empty;
                    string query = Query(searched);
                    return [Event(Searched(id, query)), Event(new PromptToolResultEvent { Id = id, Output = query, IsError = false })];
                case "item/started" when values.TryGetProperty("item", out JsonElement started) && ItemKind(started) == "mcpToolCall":
                    return [Event(Call(started))];
                case "item/started" when values.TryGetProperty("item", out JsonElement begun) && ItemKind(begun) is "agentMessage" or "reasoning":
                    return [new PromptEngineEvent { Kind = PromptEngineEventKind.Working }];
                case "mcpServer/startupStatus/updated":
                    return PromptEngineEvent.Server(Text(values, "name"), Text(values, "status"), Text(values, "error"));
                case "item/completed" when values.TryGetProperty("item", out JsonElement done) && ItemKind(done) == "mcpToolCall":
                    return [Event(Result(done))];
                default:
                    return [];
            }
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return [];
        }
    }

    private PromptEngineEvent Event(PromptEvent output)
        => new() { Kind = PromptEngineEventKind.Event, Event = output };

    private string? ItemKind(JsonElement item)
        => item.TryGetProperty("type", out JsonElement kind) ? kind.GetString() : null;

    private PromptToolCallEvent Call(JsonElement item)
        => new()
        {
            Id = item.GetProperty("id").GetString() ?? string.Empty,
            Server = item.TryGetProperty("server", out JsonElement server) ? server.GetString() : null,
            Name = item.TryGetProperty("tool", out JsonElement tool) ? tool.GetString() ?? string.Empty : string.Empty,
            Input = (item.TryGetProperty("arguments", out JsonElement arguments) ? arguments : default).AsInput()
        };

    private PromptToolCallEvent Searched(string id, string query)
        => new() { Id = id, Server = "liveai", Name = "search_web", Input = JsonElement.Parse(new JsonObject { ["query"] = query }.ToJsonString()) };

    // Opening or looking through a page is reported by Codex as a search too, with the address in place of what was searched for.
    private string Query(JsonElement item)
    {
        JsonElement action = item.TryGetProperty("action", out JsonElement found) && found.ValueKind == JsonValueKind.Object ? found : default;
        return Text(item, "query") ?? Text(action, "query") ?? Text(action, "url") ?? string.Empty;
    }

    private string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private PromptToolResultEvent Result(JsonElement item)
    {
        bool failed = item.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.Object || item.TryGetProperty("status", out JsonElement status) && status.GetString() == "failed";
        string output = failed && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out JsonElement message) ? message.GetString() ?? string.Empty : item.TryGetProperty("result", out JsonElement result) && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array ? string.Join("\n", content.EnumerateArray().Where(part => part.TryGetProperty("text", out _)).Select(part => part.GetProperty("text").GetString())) : string.Empty;
        return new PromptToolResultEvent { Id = item.GetProperty("id").GetString() ?? string.Empty, Output = output, IsError = failed };
    }

    private IEnumerable<PromptHistoryEntry> Entries(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (!root.TryGetProperty("payload", out JsonElement payload) || payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("type", out JsonElement kind) || !root.TryGetProperty("type", out JsonElement outer))
            {
                return [];
            }

            DateTimeOffset? time = root.TryGetProperty("timestamp", out JsonElement stamp) && stamp.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(stamp.GetString(), out DateTimeOffset parsed) ? parsed : null;
            string? message = payload.TryGetProperty("message", out JsonElement text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;

            return (outer.GetString(), kind.GetString()) switch
            {
                ("event_msg", "user_message") when message is not null => [new PromptHistoryEntry { Event = new PromptInputEvent { Text = message }, Time = time, Point = default }],
                ("event_msg", "agent_message") when message is not null => [new PromptHistoryEntry { Event = new PromptMessageEvent { Text = message }, Time = time, Point = default }],
                ("event_msg", "mcp_tool_call_end") => Call(payload, time),
                ("event_msg", "web_search_end") => Search(payload, time),
                _ => []
            };
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return [];
        }
    }

    private IEnumerable<PromptHistoryEntry> Search(JsonElement payload, DateTimeOffset? time)
    {
        string id = Text(payload, "call_id") ?? string.Empty;
        string query = Query(payload);
        return [new PromptHistoryEntry { Event = Searched(id, query), Time = time, Point = default }, new PromptHistoryEntry { Event = new PromptToolResultEvent { Id = id, Output = query, IsError = false }, Time = time, Point = default }];
    }

    private IEnumerable<PromptHistoryEntry> Call(JsonElement payload, DateTimeOffset? time)
    {
        JsonElement invocation = payload.GetProperty("invocation");
        string output = string.Empty;
        bool failed = false;

        if (payload.TryGetProperty("result", out JsonElement result) && result.ValueKind == JsonValueKind.Object)
        {
            output = result.TryGetProperty("Ok", out JsonElement ok) && ok.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array
                ? string.Join("\n", content.EnumerateArray().Where(part => part.TryGetProperty("text", out _)).Select(part => part.GetProperty("text").GetString()))
                : result.TryGetProperty("Err", out JsonElement error) ? error.ToString() : string.Empty;
            failed = result.TryGetProperty("Err", out _);
        }

        string id = payload.TryGetProperty("call_id", out JsonElement call) ? call.GetString() ?? string.Empty : string.Empty;

        return
        [
            new PromptHistoryEntry
            {
                Event = new PromptToolCallEvent
                {
                    Id = id,
                    Server = invocation.TryGetProperty("server", out JsonElement server) ? server.GetString() : null,
                    Name = invocation.GetProperty("tool").GetString() ?? string.Empty,
                    Input = (invocation.TryGetProperty("arguments", out JsonElement arguments) ? arguments : default).AsInput()
                },
                Time = time,
                Point = default
            },
            new PromptHistoryEntry { Event = new PromptToolResultEvent { Id = id, Output = output, IsError = failed }, Time = time, Point = default }
        ];
    }

    private string[] Isolated() =>
    [
        .. withheld.Where(feature => feature != "apps" || Connectors.Count == 0).SelectMany(feature => (string[])["-c", $"features.{feature}=false"]),
        .. Connected(),
        .. access,
        .. (catalog ?? throw new InvalidOperationException("Codex was not prepared, so it would keep tools of its own.")).Value is { } file ? (string[])["-c", $"model_catalog_json={Toml(file)}"] : []
    ];

    // Every app but the named ones stays off, and nobody is there to approve a call.
    private string[] Connected()
        => Connectors.Count == 0 ? []
            : connected.Count == 0 ? throw new InvalidOperationException("Codex was not prepared, so its connectors are not known.")
            : ["-c", "features.apps=true", "-c", $"apps={{\"_default\"={{enabled=false}},{string.Join(',', connected.Select(id => $"{Toml(id)}={{enabled=true,default_tools_approval_mode=\"approve\"}}"))}}}"];

    private string[] Untrusted(string folder) => ["-c", $"projects={{{Toml(folder)}={{trust_level=\"untrusted\"}}}}", .. LeadsOut(folder) ? (string[])["-c", "project_doc_max_bytes=0"] : []];

    // Codex follows a link when it reads a project's instructions, and a link can name any file of this computer.
    private bool LeadsOut(string folder)
    {
        foreach (string name in (string[])["AGENTS.md", "AGENTS.override.md"])
        {
            try
            {
                _ = DiskStore.Open(folder).Resolve(name);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        return false;
    }

    private (bool Answered, string? Error, string? Id) Forked(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("method", out _) || !root.TryGetProperty("id", out JsonElement found) || found.ValueKind != JsonValueKind.Number || !found.TryGetInt32(out int number) || number != 2)
            {
                return (false, null, null);
            }

            if (root.TryGetProperty("error", out JsonElement error))
            {
                return (true, error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out JsonElement message) && message.GetString() is { Length: > 0 } text ? text : "Codex could not branch the session.", null);
            }

            return (true, null, root.TryGetProperty("result", out JsonElement result) && result.TryGetProperty("thread", out JsonElement thread) && thread.TryGetProperty("id", out JsonElement id) ? id.GetString() : null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return (false, null, null);
        }
    }

    private async Task<string> TurnOf(string path, long position, CancellationToken cancellation = default)
    {
        string? turn = null;

        foreach ((long offset, string line) in await new ForwardLineReader().Read(path, cancellation))
        {
            if (turn is not null && offset > position)
            {
                break;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;

                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out JsonElement type) && type.GetString() == "event_msg" && root.TryGetProperty("payload", out JsonElement payload) && payload.TryGetProperty("type", out JsonElement kind) && kind.GetString() == "task_started" && payload.TryGetProperty("turn_id", out JsonElement id) && id.GetString() is { Length: > 0 } found)
                {
                    turn = found;
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
            }
        }

        return turn ?? throw new PromptException(PromptFailureKind.NotFound, "The conversation has no turn to branch at.", "point_missing");
    }

    // Codex keeps a list of its conversations with their first prompts beside them, which only it can take one from.
    private async Task DeleteThread(string aiSessionId, CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(deleteTimeout);

        try
        {
            await foreach (string line in turns.Exchange(Identifier, AppServer(null), Requests("thread/delete", new JsonObject { ["threadId"] = aiSessionId }), false, limit.Token))
            {
                if (Forked(line).Answered)
                {
                    return;
                }
            }
        }
        catch (PromptException)
        {
            // Without Codex the conversation itself is still deleted.
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
        }
    }

    private string[] Requests(string method, JsonObject parameters)
        =>
        [
            """{"id":1,"method":"initialize","params":{"clientInfo":{"name":"Markwardt.LiveAi","version":"1"},"capabilities":{"experimentalApi":true}}}""",
            """{"method":"initialized"}""",
            new JsonObject { ["id"] = 2, ["method"] = method, ["params"] = parameters }.ToJsonString()
        ];

    // In the library's own state folder, whose list of conversations is the one that is used.
    private ProcessStartInfo AppServer(string? apiKey)
    {
        ProcessStartInfo start = NewStart(Path.GetTempPath());

        start.ArgumentList.Add("app-server");
        Address(start);

        start.Environment["CODEX_HOME"] = homes.Prepare(home);

        if (apiKey is not null)
        {
            start.Environment["CODEX_API_KEY"] = apiKey;
        }

        if (!OperatingSystem.IsWindows())
        {
            confinement.BlockGit(start);
        }

        return start;
    }

    private string Toml(string text)
    {
        StringBuilder builder = new("\"");

        foreach (char letter in text)
        {
            builder.Append(letter switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                < ' ' or '\u007f' => $"\\u{(int)letter:X4}",
                _ => letter.ToString()
            });
        }

        return builder.Append('"').ToString();
    }

    /// <summary>
    /// Reads what went wrong from a failed turn or an error notification.
    /// </summary>
    /// <param name="turn">The turn or the parameters, whose error is read.</param>
    /// <returns>The failure.</returns>
    internal PromptFailure Failure(JsonElement turn)
    {
        JsonElement error = turn.TryGetProperty("error", out JsonElement given) && given.ValueKind == JsonValueKind.Object ? given : default;
        (string? code, int? status) = ErrorInfo(error);
        PromptFailureKind kind = code switch
        {
            "usageLimitExceeded" => PromptFailureKind.UsageLimit,
            "rateLimitExceeded" => PromptFailureKind.RateLimit,
            "serverOverloaded" => PromptFailureKind.Overloaded,
            "contextWindowExceeded" => PromptFailureKind.ContextFull,
            "unauthorized" => PromptFailureKind.Authentication,
            "badRequest" => PromptFailureKind.InvalidRequest,
            "cyberPolicy" or "bioPolicy" or "misalignmentPolicyViolation" => PromptFailureKind.Refused,
            "httpConnectionFailed" or "responseStreamConnectionFailed" or "responseStreamDisconnected" or "responseTooManyFailedAttempts" => status switch
            {
                401 => PromptFailureKind.Authentication,
                429 => PromptFailureKind.RateLimit,
                503 or 529 => PromptFailureKind.Overloaded,
                null when code != "responseTooManyFailedAttempts" => PromptFailureKind.Connection,
                _ => PromptFailureKind.Unknown
            },
            _ => PromptFailureKind.Unknown
        };

        return new PromptFailure { Kind = kind, Message = Message(error), Code = code, IsRetryable = kind.IsRetryable, ResetsAt = kind == PromptFailureKind.UsageLimit ? windowsKept.ResetsAt() : null };
    }

    // The name of an error, which is a string, or an object with the name as its only key.
    private (string? Code, int? Status) ErrorInfo(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object || !error.TryGetProperty("codexErrorInfo", out JsonElement info))
        {
            return (null, null);
        }

        if (info.ValueKind == JsonValueKind.String)
        {
            return (info.GetString(), null);
        }

        if (info.ValueKind != JsonValueKind.Object || info.EnumerateObject().FirstOrDefault() is not { Name.Length: > 0 } only)
        {
            return (null, null);
        }

        return (only.Name, only.Value.ValueKind == JsonValueKind.Object && only.Value.TryGetProperty("httpStatusCode", out JsonElement status) && status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out int number) ? number : null);
    }

    private string Message(JsonElement error)
    {
        string message = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out JsonElement text) && text.ValueKind == JsonValueKind.String && text.GetString() is { Length: > 0 } found ? found : "Codex failed.";

        try
        {
            using JsonDocument inner = JsonDocument.Parse(message);
            return inner.RootElement.ValueKind == JsonValueKind.Object && inner.RootElement.TryGetProperty("error", out JsonElement detail) && detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("message", out JsonElement nested) && nested.ValueKind == JsonValueKind.String && nested.GetString() is { Length: > 0 } unwrapped ? unwrapped : message;
        }
        catch (JsonException)
        {
            return message;
        }
    }

    private PromptRetryEvent Retry(JsonElement values)
    {
        PromptFailure failure = Failure(values);

        // While it retries, the message only counts the attempts and the cause is beside it.
        if (values.GetProperty("error").TryGetProperty("additionalDetails", out JsonElement details) && details.ValueKind == JsonValueKind.String && details.GetString() is { Length: > 0 } cause)
        {
            failure = failure with { Message = cause };
        }

        // Codex gives no number; its process counts.
        return new PromptRetryEvent { Attempt = 1, Failure = failure };
    }
}
