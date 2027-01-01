namespace Markwardt.LiveAi;

/// <summary>
/// Claude Code (<c>claude -p</c>), which runs a prompt in a process of its own or in one that stays and takes prompts as it is given them.
/// </summary>
/// <param name="command">The command that starts Claude Code.</param>
/// <param name="configFolder">The folder Claude Code keeps its state in, or <see langword="null" /> for <c>CLAUDE_CONFIG_DIR</c> or <c>.claude</c> in the user's home folder. It is also passed to the tool as <c>CLAUDE_CONFIG_DIR</c>, so the library and the tool look in the same place.</param>
internal sealed class ClaudeEngine(string command = "claude", string? configFolder = null) : IPromptEngine
{
    private readonly ITurnRunner turns = new TurnRunner();

    private readonly PromptNotices notices = new();

    private IPromptToolVersion? version;

    private IClaudeConnectors? connectors;

    private volatile ClaudeConnectorAccess? connected;

    private readonly IConfinement confinement = new Confinement();
    private readonly IClaudeMemory memory = new ClaudeMemory();

    private readonly string[] access = ["--permission-mode", "dontAsk", "--tools", string.Empty];

    private readonly IHostNotes hosted = new HostNotes();

    private readonly string state = configFolder ?? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

    // What Claude Code writes by itself in the name of the user.
    private readonly string[] interruptions = ["[Request interrupted by user]", "[Request interrupted by user for tool use]"];

    private string Projects => Path.Combine(state, "projects");

    /// <summary>
    /// Gets how long a listing of the models waits for the tool before it gives none.
    /// </summary>
    internal TimeSpan ModelsTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets whether the limits of the command line are those of Windows.
    /// </summary>
    internal bool IsWindows { get; init; } = OperatingSystem.IsWindows();

    /// <summary>
    /// Gets the folder Claude Code keeps the logs of the servers of its sessions in.
    /// </summary>
    internal string LogFolder { get; init; } = OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "claude-cli-nodejs", "Cache")
        : OperatingSystem.IsMacOS() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches", "claude-cli-nodejs")
        : Path.Combine(Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } cache ? cache : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"), "claude-cli-nodejs");

    /// <summary>
    /// Gets the variables of the application that Claude Code is not given.
    /// </summary>
    internal IToolVariables Variables { get; init; } = new ClaudeVariables();

    /// <summary>
    /// Gets the address the API is at, or <see langword="null" /> for the usual one.
    /// </summary>
    internal Uri? BaseUrl { get; init; }

    /// <summary>
    /// Gets the connectors of the account the AI may use, by identifier or name.
    /// </summary>
    internal IReadOnlyList<string> Connectors { get; init; } = [];

    /// <inheritdoc />
    public string Identifier => "Claude Code";

    /// <inheritdoc />
    public PromptProvider Provider => PromptProvider.Claude;

    /// <inheritdoc />
    public bool CanPersist => true;

    /// <inheritdoc />
    public bool KeepsInstructions => false;

    /// <inheritdoc />
    public bool SchemaPerTurn => false;

    /// <inheritdoc />
    public bool NeedsFiles => false;

    /// <inheritdoc />
    public bool NativeSearch => true;

    /// <inheritdoc />
    public bool TimesRetriesFromLatest => true;

    /// <summary>
    /// Gets the line that makes the process stop what it is doing and wait for the next prompt.
    /// </summary>
    public string? InterruptFrame => """{"type":"control_request","request_id":"liveai-interrupt","request":{"subtype":"interrupt"}}""";

    /// <inheritdoc />
    public PromptToolSupport? Support { get; } = new() { Lowest = new(2, 1, 355), Tested = new(2, 1, 358) };

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels { get; init; }

    /// <inheritdoc />
    public IReadOnlyList<PromptModel> FallbackModels { get; } = [.. new[] { "haiku", "sonnet", "opus", "fable" }
        .Select(alias => new PromptModel { Id = alias, Name = alias.Capitalized(), AcceptsImages = true, CallsTools = true, Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "medium", "high", "max"], "medium")] })];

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
        => Find(aiSessionId) is not null;

    /// <inheritdoc />
    public string FormatSchema(JsonElement schema)
        => schema.GetRawText();

    /// <inheritdoc />
    /// <remarks>It finds the connectors, which a start with some needs.</remarks>
    public Task Prepare(PromptEngineStart start, CancellationToken cancellation = default)
        => FindConnectors(cancellation);

    private async Task FindConnectors(CancellationToken cancellation = default)
    {
        if (Connectors.Count > 0)
        {
            connected = await (connectors ??= new ClaudeConnectors(arguments =>
            {
                ProcessStartInfo asking = NewStart(Path.GetTempPath());

                foreach (string argument in arguments)
                {
                    asking.ArgumentList.Add(argument);
                }

                Configure(asking, null);
                return asking;
            })).Find(Connectors, cancellation);
        }
    }

    /// <inheritdoc />
    public ProcessStartInfo CreateStart(PromptEngineStart start)
        => Start(start, false);

    /// <inheritdoc />
    public ProcessStartInfo CreatePersistentStart(PromptEngineStart start)
        => Start(start, true);

    /// <inheritdoc />
    public bool Accepts(string mediaType)
        => mediaType.IsImage() || mediaType == "application/pdf";

    /// <inheritdoc />
    public ProcessStartInfo CreateAttachmentStart(PromptEngineStart start)
        => Start(start, true);

    /// <inheritdoc />
    public string Frame(PromptInput input)
    {
        JsonObject frame = new()
        {
            ["type"] = "user",
            ["message"] = new JsonObject
            {
                ["role"] = "user",
                ["content"] = input.Attachments.Count == 0 && input.Notes.Count == 0
                    ? input.Text
                    : new JsonArray([.. input.Notes.Select(note => new JsonObject { ["type"] = "text", ["text"] = hosted.Format(note) }), .. input.Attachments.Select(Block), .. input.Text.Length == 0 ? Array.Empty<JsonObject>() : [new JsonObject { ["type"] = "text", ["text"] = input.Text }]])
            }
        };

        // The tool repeats the identifier when it records the message.
        if (input.Id is not null)
        {
            frame["uuid"] = input.Id;
        }

        return frame.ToJsonString();
    }

    /// <inheritdoc />
    public string Plain(PromptInput input)
        => hosted.Format(input);

    /// <inheritdoc />
    public IPromptProcess Attach(Process process, PromptEngineStart start)
        => new ClaudeProcess(this, process, start);

    /// <inheritdoc />
    public async Task<PromptBranch> Branch(PromptEngineStart source, PromptHistoryPoint? at, CancellationToken cancellation = default)
    {
        string? origin = source.AiSessionId ?? source.ForkedFrom;

        if (origin is null)
        {
            return new PromptBranch();
        }

        if (at is null)
        {
            return new PromptBranch { ForkedFrom = origin, ForkedAt = source.AiSessionId is null ? source.ForkedAt : null };
        }

        string path = Find(origin) ?? throw new PromptException(PromptFailureKind.NotFound, $"The Claude Code session {origin} to branch from was not found.", "conversation_missing");
        return new PromptBranch { ForkedFrom = origin, ForkedAt = await TurnEnd(path, at.Value.Position, cancellation) };
    }

    /// <inheritdoc />
    /// <remarks>Claude Code only branches by itself at the first prompt of a branch, and not at a point from before the conversation was compacted. Its stored conversation is only ever added to, so the lines from before the moment are exactly what it held then: they are copied as a conversation of the branch's own.</remarks>
    public async Task<PromptBranch> BranchFinished(PromptEngineStart source, DateTimeOffset before, CancellationToken cancellation = default)
    {
        // A branch that never had a prompt still is the point it was made at.
        if (source.AiSessionId is not { } origin)
        {
            return await Branch(source, null, cancellation);
        }

        return await Copy(source.WorkingFolder, origin, line => Stamp(line).Time >= before, null, cancellation) ?? new PromptBranch();
    }

    /// <inheritdoc />
    public async Task<PromptBranch> Materialize(PromptEngineStart source, CancellationToken cancellation = default)
        => source.AiSessionId is null && source.ForkedFrom is { } origin && await Copy(source.WorkingFolder, origin, _ => false, source.ForkedAt, cancellation) is { } copy
            ? copy
            : new PromptBranch { AiSessionId = source.AiSessionId, ForkedFrom = source.ForkedFrom, ForkedAt = source.ForkedAt };

    // Copies a stored conversation up to a place as one of its own, or gives nothing when the AI had said nothing by then.
    private async Task<PromptBranch?> Copy(string workingFolder, string origin, Func<string, bool> stops, string? through, CancellationToken cancellation)
    {
        // A session that was moved leaves older copies behind, so the one of the folder it works in comes first.
        string current = Path.Combine(ProjectFolder(workingFolder), $"{origin}.jsonl");
        string path = File.Exists(current) ? current : Find(origin) ?? throw new PromptException(PromptFailureKind.NotFound, $"The Claude Code session {origin} to branch from was not found.", "conversation_missing");
        string id = Guid.NewGuid().ToString();
        List<string> kept = [];
        bool answered = false;

        await using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            using StreamReader reader = new(stream);

            while (await reader.ReadLineAsync(cancellation) is { } line)
            {
                if (stops(line))
                {
                    break;
                }

                // A line that is still being written is not part of the conversation yet.
                if (Stamp(line).Whole)
                {
                    answered |= Message(line) is { Answer: true };
                    kept.Add(line.Replace($"\"sessionId\":\"{origin}\"", $"\"sessionId\":\"{id}\"", StringComparison.Ordinal));

                    if (through is not null && line.Contains($"\"uuid\":\"{through}\"", StringComparison.Ordinal))
                    {
                        break;
                    }
                }
            }
        }

        if (!answered)
        {
            return null;
        }

        string folder = Path.GetDirectoryName(path)!;
        string unfinished = Path.Combine(folder, $"{id}.partial");
        await File.WriteAllLinesAsync(unfinished, kept, cancellation);
        File.Move(unfinished, Path.Combine(folder, $"{id}.jsonl"));

        if (Path.Combine(folder, origin) is { } extras && Directory.Exists(extras))
        {
            CopyFolder(extras, Path.Combine(folder, id));
        }

        return new PromptBranch { AiSessionId = id };
    }

    /// <inheritdoc />
    public async Task DeleteSession(string aiSessionId, CancellationToken cancellation = default)
    {
        List<string> paths = [.. FindAll(aiSessionId)];

        // The logs come before the conversation, so a tool that was ended early can leave them alone.
        foreach (string logs in paths.Count == 0 && Directory.Exists(LogFolder) ? Directory.GetDirectories(LogFolder) : [])
        {
            Forget(logs, aiSessionId);
        }

        foreach (string path in paths)
        {
            string folder = Path.GetDirectoryName(path)!;
            string? workspace = await Workspace(path, folder, cancellation);
            File.Delete(path);
            Remove(Path.Combine(folder, aiSessionId));
            Forget(Path.Combine(LogFolder, Path.GetFileName(folder)), aiSessionId);

            // The memory of a folder is of no use any more once the folder is gone, and none was kept when it is empty.
            if (!Directory.EnumerateFiles(folder, "*.jsonl").Any() && (workspace is not null && !Directory.Exists(workspace) || !Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any()))
            {
                Directory.Delete(folder, true);
            }
        }

        foreach (string kept in (string[])["file-history", "session-env", "tasks"])
        {
            Remove(Path.Combine(state, kept, aiSessionId));
        }

        foreach ((string kept, string names) in ((string, string)[])[("debug", $"{aiSessionId}.txt"), ("todos", $"{aiSessionId}*")])
        {
            foreach (string file in Directory.Exists(Path.Combine(state, kept)) ? Directory.GetFiles(Path.Combine(state, kept), names) : [])
            {
                File.Delete(file);
            }
        }
    }

    /// <inheritdoc />
    public Task MoveSession(string aiSessionId, string folder, CancellationToken cancellation = default)
    {
        string target = ProjectFolder(folder);
        string destination = Path.Combine(target, $"{aiSessionId}.jsonl");

        string path = Find(aiSessionId) ?? throw new PromptException(PromptFailureKind.NotFound, $"The Claude Code session {aiSessionId} to move was not found.", "conversation_missing");

        // A conversation that is already there is only out of date when the session was in this folder before and went on elsewhere.
        if (path == destination || (File.Exists(destination) && File.GetLastWriteTimeUtc(destination) >= File.GetLastWriteTimeUtc(path)))
        {
            return Task.CompletedTask;
        }

        Directory.CreateDirectory(target);
        string unfinished = Path.Combine(target, $"{aiSessionId}.{Guid.NewGuid():N}.partial");
        File.Copy(path, unfinished);
        File.Move(unfinished, destination, true);

        if (Path.Combine(Path.GetDirectoryName(path)!, aiSessionId) is { } extras && Directory.Exists(extras))
        {
            CopyFolder(extras, Path.Combine(target, aiSessionId));
        }

        return Task.CompletedTask;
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

        // Read from the newest, so a thinking block that may be a note waits for the block before it to show whether it is one.
        (string Kind, string? Message) newer = default;
        (PromptHistoryEntry Entry, string Message)? note = null;

        await foreach ((long offset, string line) in new ReverseLineReader().Read(stream, before?.Position, cancellation))
        {
            IReadOnlyList<(string Kind, string? Message, PromptHistoryEntry? Entry, string? Thought)> blocks = Stored(line);

            for (int index = blocks.Count - 1; index >= 0; index--)
            {
                (string kind, string? message, PromptHistoryEntry? entry, string? thought) = blocks[index];

                if (note is { } waiting)
                {
                    note = null;

                    if (kind == "thinking" && message == waiting.Message && waiting.Entry.Point.IsBefore(before))
                    {
                        yield return waiting.Entry;
                    }
                }

                PromptHistoryPoint point = new(offset, index);

                if (thought is not null && message is not null && newer.Kind == "tool_use" && newer.Message == message)
                {
                    note = (new PromptHistoryEntry { Event = new PromptMessageEvent { Text = thought }, Time = Stamp(line).Time, Point = point }, message);
                }

                newer = (kind, message);

                if (entry is not null && point.IsBefore(before))
                {
                    yield return entry with { Point = point };
                }
            }
        }
    }

    /// <summary>
    /// Reads which conversation a line belongs to, which may not be stored yet.
    /// </summary>
    /// <param name="line">The line the tool wrote.</param>
    /// <returns>The identifier, or <see langword="null" /> when the line has none.</returns>
    public string? Conversation(string line)
    {
        if (!line.Contains("\"session_id\"", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            return Value(document.RootElement, "session_id");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public Func<string, IReadOnlyList<PromptEngineEvent>> CreateReader()
    {
        IClaudeThinking thinking = new ClaudeThinking(notices);
        return line => thinking.Apply(line, Parse(line));
    }

    /// <inheritdoc />
    public IReadOnlyList<PromptEngineEvent> Parse(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type))
            {
                return [];
            }

            bool main = !root.TryGetProperty("parent_tool_use_id", out JsonElement parent) || parent.ValueKind == JsonValueKind.Null;

            switch (type.GetString())
            {
                // The tool words an error of the API as if the AI said it. The result that follows reports the failure.
                case "assistant" when main && IsApiError(root):
                    return Conversation(root);
                case "assistant" when main:
                    return [.. Conversation(root), .. Blocks(root.GetProperty("message").GetProperty("content"))];
                case "stream_event" when main && Starts(root):
                    return Conversation(root);
                case "user" when main && root.GetProperty("message").TryGetProperty("content", out JsonElement results) && results.ValueKind == JsonValueKind.Array:
                    return [.. results.EnumerateArray().Where(block => Kind(block) == "tool_result").Select(Result)];
                case "stream_event" when main && root.TryGetProperty("event", out JsonElement streamed) && Delta(streamed) is { } delta:
                    return [Event(new PromptDeltaEvent { Text = delta })];
                case "stream_event" when main && root.TryGetProperty("event", out JsonElement reasoned) && Reasoning(reasoned) is { } reasoning:
                    return [Event(reasoning)];
                case "system" when root.TryGetProperty("subtype", out JsonElement subtype) && subtype.GetString() == "status" && root.TryGetProperty("status", out JsonElement status) && status.GetString() == "compacting":
                    return [Event(new PromptNoticeEvent { Text = notices.Compacting })];
                case "system" when Value(root, "subtype") == "status" && Value(root, "compact_result") == "failed":
                    string reason = Value(root, "compact_error") ?? "Claude Code could not compact the conversation.";
                    return [new PromptEngineEvent { Kind = PromptEngineEventKind.Uncompacted, Text = reason, Failure = new PromptFailure { Kind = PromptFailureKind.Unknown, Message = reason } }];
                case "system" when Value(root, "subtype") == "thinking_tokens":
                    return [new PromptEngineEvent { Kind = PromptEngineEventKind.Working }];
                // The reason of one that failed is only told when asked for.
                case "system" when Value(root, "subtype") == "init" && root.TryGetProperty("mcp_servers", out JsonElement servers) && servers.ValueKind == JsonValueKind.Array:
                    return [.. servers.EnumerateArray().Where(server => Value(server, "status") == "connected").SelectMany(Server)];
                case "control_response" when root.TryGetProperty("response", out JsonElement answered) && answered.TryGetProperty("response", out JsonElement told) && told.ValueKind == JsonValueKind.Object && told.TryGetProperty("mcpServers", out JsonElement states) && states.ValueKind == JsonValueKind.Array:
                    return [.. states.EnumerateArray().SelectMany(Server)];
                case "system" when Value(root, "subtype") == "api_retry":
                    return [Event(Retry(root))];
                case "system" when Value(root, "subtype") == "model_refusal_fallback" && Value(root, "scope") != "local" && Value(root, "fallback_model") is { } fallback:
                    return [Event(new PromptModelChangedEvent { From = Value(root, "original_model"), To = fallback, Reason = "refusal" })];
                case "system" when Value(root, "subtype") == "informational" && root.TryGetProperty("model_restriction", out JsonElement restriction) && Value(restriction, "effective_model") is { } effective:
                    return [Event(new PromptModelChangedEvent { From = Value(restriction, "requested_model"), To = effective, Reason = "restriction" })];
                case "rate_limit_event" when root.TryGetProperty("rate_limit_info", out JsonElement info):
                    PromptEngineEvent[] windowed = Windows(info) is { } windows ? [Event(new PromptWindowsEvent { Windows = windows })] : [];
                    return Value(info, "status") is { } allowed ? [.. windowed, new PromptEngineEvent { Kind = PromptEngineEventKind.Limited, Failure = allowed == "rejected" ? new PromptFailure { Kind = PromptFailureKind.UsageLimit, Message = "The usage limit is reached.", ResetsAt = Reset(info) } : null }] : windowed;
                // Claude Code gave up on the schema by itself, which the session handles as it does any wrong answer.
                case "result" when Value(root, "terminal_reason") == "structured_output_retry_exhausted" || Value(root, "subtype") == "error_max_structured_output_retries":
                    return [.. Conversation(root), .. Usage(root) is { } wasted ? (PromptEngineEvent[])[Event(new PromptUsageEvent { Usage = wasted })] : [], new PromptEngineEvent { Kind = PromptEngineEventKind.Finished }];
                case "result" when root.TryGetProperty("is_error", out JsonElement error) && error.ValueKind == JsonValueKind.True:
                    PromptFailure cause = Failure(root);
                    PromptEngineEvent failure = new() { Kind = PromptEngineEventKind.Failed, Text = cause.Message, Failure = cause };
                    return Usage(root) is { } spent && (spent.InputTokens > 0 || spent.CachedInputTokens > 0 || spent.OutputTokens > 0) ? [Event(new PromptUsageEvent { Usage = spent }), failure] : [failure];
                case "result":
                    List<PromptEngineEvent> events = [.. Conversation(root)];

                    if (root.TryGetProperty("structured_output", out JsonElement structured) && structured.ValueKind == JsonValueKind.Object)
                    {
                        events.Add(new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = structured.GetRawText() });
                    }

                    if (Usage(root) is { } usage)
                    {
                        events.Add(Event(new PromptUsageEvent { Usage = usage }));
                    }

                    events.Add(new PromptEngineEvent { Kind = PromptEngineEventKind.Finished });
                    return events;
                default:
                    return [];
            }
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return [];
        }
    }

    /// <summary>
    /// Reads how much of the subscription is used, with the tool's own <c>/usage</c> command and without sending a prompt.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The session, the week and the week of each single model the plan limits.</returns>
    /// <exception cref="PromptException">The tool reported no limits (an API key has none), did not answer in time or could not be started.</exception>
    public Task<IReadOnlyList<PromptWindow>> GetWindows(CancellationToken cancellation = default)
        => new ClaudeUsage(command, configFolder, Variables, BaseUrl).Read(cancellation);

    /// <summary>
    /// Lists the models of Claude Code, as the tool itself reports them to a client (the same list its model picker shows, with the effort levels each model accepts). The pinned versions it lists are included, and its own <c>default</c> entry is not, since it is a name for one of the others.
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
            ProcessStartInfo start = NewStart(Path.GetTempPath());

            foreach (string argument in (string[])["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--strict-mcp-config", .. access])
            {
                start.ArgumentList.Add(argument);
            }

            Configure(start, apiKey);

            await foreach (string line in turns.Exchange(Identifier, start, ["""{"type":"control_request","request_id":"liveai-models","request":{"subtype":"initialize"}}"""], false, limit.Token))
            {
                if (ReadModels(line) is { } models)
                {
                    return models;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
        }
        catch (PromptException)
        {
        }

        return [];
    }

    /// <inheritdoc />
    public async Task<ProcessStartInfo> CreateTestStart(string? apiKey, CancellationToken cancellation = default)
    {
        await FindConnectors(cancellation);
        ProcessStartInfo start = NewStart(Path.GetTempPath());

        foreach (string argument in (string[])["-p", "--output-format", "stream-json", "--verbose", "--model", "haiku", "--effort", "low", "--strict-mcp-config", "--no-session-persistence", "--system-prompt", "Be terse.", .. access])
        {
            start.ArgumentList.Add(argument);
        }

        Configure(start, apiKey);
        return start;
    }

    private void Configure(ProcessStartInfo start, string? apiKey)
    {
        if (configFolder is not null)
        {
            start.Environment["CLAUDE_CONFIG_DIR"] = configFolder;
        }

        if (apiKey is not null)
        {
            start.Environment["ANTHROPIC_API_KEY"] = apiKey;
            // A key in the user's settings would otherwise replace this one. Never without a key, as it also turns the subscription's sign in off.
            start.Environment["CLAUDE_CODE_PROVIDER_MANAGED_BY_HOST"] = "1";
        }

        if (BaseUrl is not null)
        {
            start.Environment["ANTHROPIC_BASE_URL"] = BaseUrl.AbsoluteUri.TrimEnd('/');
        }
    }

    private ProcessStartInfo NewStart(string workingDirectory)
    {
        ProcessStartInfo start = new(command) { WorkingDirectory = workingDirectory };
        Variables.Remove(start);
        return start;
    }

    private IReadOnlyList<PromptModel>? ReadModels(string line)
    {
        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type) || type.GetString() != "control_response" || !root.TryGetProperty("response", out JsonElement envelope) || envelope.ValueKind != JsonValueKind.Object || !envelope.TryGetProperty("request_id", out JsonElement id) || id.GetString() != "liveai-models")
            {
                return null;
            }

            if (!envelope.TryGetProperty("response", out JsonElement body) || body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("models", out JsonElement models) || models.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            try
            {
                return [.. models.EnumerateArray().Where(model => model.ValueKind == JsonValueKind.Object && model.TryGetProperty("value", out JsonElement value) && value.GetString() is { Length: > 0 } name && name != "default").Select(Read)];
            }
            catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException)
            {
                return [];
            }
        }
    }

    private PromptModel Read(JsonElement model)
    {
        string[] efforts = model.TryGetProperty("supportedEffortLevels", out JsonElement levels) && levels.ValueKind == JsonValueKind.Array ? [.. levels.EnumerateArray().Select(level => level.GetString()).OfType<string>()] : [];

        return new PromptModel
        {
            Id = model.GetProperty("value").GetString()!,
            ResolvedId = model.TryGetProperty("resolvedModel", out JsonElement resolved) && resolved.ValueKind == JsonValueKind.String ? resolved.GetString() : null,
            Name = model.TryGetProperty("displayName", out JsonElement name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null,
            Description = model.TryGetProperty("description", out JsonElement description) && description.ValueKind == JsonValueKind.String ? description.GetString() : null,
            Settings = efforts.Length == 0 ? [] : [PromptModelSetting.Choose("effort", "Effort", efforts)]
        };
    }

    private string ProjectFolder(string folder)
    {
        string path = Path.GetFullPath(folder);

        try
        {
            path = Path.TrimEndingDirectorySeparator(new DiskStore(path, false).Resolve("."));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A folder that is gone has no links to follow.
        }

        return Path.Combine(Projects, Shortened(path));
    }

    // As Claude Code names it, which puts a hash of the whole path behind the start of a long one.
    private string Shortened(string path)
    {
        string name = Regex.Replace(path, "[^a-zA-Z0-9]", "-");

        if (name.Length <= 200)
        {
            return name;
        }

        long hash = Math.Abs((long)path.Aggregate(0, (sum, letter) => unchecked((sum * 31) + letter)));
        StringBuilder digits = new();

        do
        {
            digits.Insert(0, "0123456789abcdefghijklmnopqrstuvwxyz"[(int)(hash % 36)]);
            hash /= 36;
        }
        while (hash > 0);

        return $"{name[..200]}-{digits}";
    }

    private (bool Whole, DateTimeOffset? Time) Stamp(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            return (true, document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("timestamp", out JsonElement stamp) && stamp.ValueKind == JsonValueKind.String && stamp.TryGetDateTimeOffset(out DateTimeOffset time) ? time : null);
        }
        catch (JsonException)
        {
            return (false, null);
        }
    }

    // A session that moved to another folder leaves its older copy behind, and the one written last is the one in use.
    private string? Find(string aiSessionId)
        => FindAll(aiSessionId).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

    private IEnumerable<string> FindAll(string aiSessionId)
        => Directory.Exists(Projects) ? Directory.EnumerateFiles(Projects, $"{aiSessionId}.jsonl", SearchOption.AllDirectories).ToList() : [];

    // The folder a conversation was in while it was stored here, which its lines name.
    private async Task<string?> Workspace(string path, string folder, CancellationToken cancellation = default)
    {
        await foreach (string line in File.ReadLinesAsync(path, cancellation))
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(line);

                if (Value(document.RootElement, "cwd") is { } found && Shortened(found) == Path.GetFileName(folder))
                {
                    return found;
                }
            }
            catch (JsonException)
            {
            }
        }

        return null;
    }

    private void Remove(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    // Every start of the tool leaves a log for each of its servers, which names its session in the first line.
    private void Forget(string logs, string aiSessionId)
    {
        if (!Directory.Exists(logs))
        {
            return;
        }

        try
        {
            foreach (string folder in Directory.GetDirectories(logs, "mcp-logs-*"))
            {
                string[] files = [.. Directory.GetFiles(folder, "*.jsonl").Where(file => File.ReadLines(file).FirstOrDefault()?.Contains($"\"sessionId\":\"{aiSessionId}\"", StringComparison.Ordinal) == true)];

                foreach (string file in files)
                {
                    File.Delete(file);
                }

                if (files.Length > 0 && !Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    Directory.Delete(folder);
                }
            }

            if (!Directory.EnumerateFileSystemEntries(logs).Any())
            {
                Directory.Delete(logs);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another session can be writing there, and Claude Code removes old logs by itself.
        }
    }

    private void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);

        foreach (string file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        }

        foreach (string folder in Directory.EnumerateDirectories(source))
        {
            CopyFolder(folder, Path.Combine(target, Path.GetFileName(folder)));
        }
    }

    private IReadOnlyList<PromptEngineEvent> Server(JsonElement server)
        => PromptEngineEvent.Server(Value(server, "name"), Value(server, "status"), Value(server, "error"));

    private bool Starts(JsonElement root)
        => root.TryGetProperty("event", out JsonElement streamed) && streamed.ValueKind == JsonValueKind.Object && streamed.TryGetProperty("type", out JsonElement type) && type.GetString() == "message_start";

    // Which conversation this is, told from the first the AI answers: waiting for the end of the turn would lose a first turn that is stopped. Not from the opening "init" line, which can come before the conversation is stored, and a session that names one that is not stored cannot be loaded.
    private IReadOnlyList<PromptEngineEvent> Conversation(JsonElement root)
        => root.TryGetProperty("session_id", out JsonElement session) && session.GetString() is { Length: > 0 } id ? [new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = id }] : [];

    private string? Delta(JsonElement streamed)
        => streamed.ValueKind == JsonValueKind.Object && streamed.TryGetProperty("type", out JsonElement type) && type.GetString() == "content_block_delta" && streamed.TryGetProperty("delta", out JsonElement delta) && delta.ValueKind == JsonValueKind.Object && delta.TryGetProperty("type", out JsonElement kind) && kind.GetString() == "text_delta" && delta.TryGetProperty("text", out JsonElement text) && text.GetString() is { Length: > 0 } written ? written : null;

    private PromptEvent? Reasoning(JsonElement streamed)
        => streamed.ValueKind == JsonValueKind.Object && streamed.TryGetProperty("type", out JsonElement type) && type.GetString() == "content_block_delta" && streamed.TryGetProperty("delta", out JsonElement delta) && delta.ValueKind == JsonValueKind.Object && delta.TryGetProperty("type", out JsonElement kind) && kind.GetString() == "thinking_delta" && delta.TryGetProperty("thinking", out JsonElement thought) && thought.GetString() is { Length: > 0 } text ? new PromptThinkingEvent { Text = text } : null;

    private async Task<string> TurnEnd(string path, long position, CancellationToken cancellation = default)
    {
        List<(long Offset, string Uuid, bool Prompt, bool Answer, bool Boundary)> lines = [];

        foreach ((long offset, string line) in await new ForwardLineReader().Read(path, cancellation))
        {
            if (Message(line) is { } found)
            {
                lines.Add((offset, found.Uuid, found.Prompt, found.Answer, found.Boundary));
            }
        }

        int index = lines.FindLastIndex(line => line.Offset <= position);

        if (index < lines.FindLastIndex(line => line.Boundary))
        {
            throw new PromptException(PromptFailureKind.Unsupported, "That point is from before the conversation was compacted, which the tool cannot branch at.");
        }

        int first = index < 0 ? 0 : lines.FindLastIndex(index, line => line.Prompt);
        first = first < 0 ? 0 : first;
        int next = lines.FindIndex(first + 1, line => line.Prompt);
        int last = (next < 0 ? lines.Count : next) - 1;

        for (int candidate = last; candidate >= first; candidate--)
        {
            if (lines[candidate].Answer)
            {
                return lines[candidate].Uuid;
            }
        }

        throw new PromptException(PromptFailureKind.NotFound, "The conversation has nothing to branch at in the exchange of that entry.", "point_missing");
    }

    private (string Uuid, bool Prompt, bool Answer, bool Boundary)? Message(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("uuid", out JsonElement uuid) || uuid.GetString() is not { Length: > 0 } id || !root.TryGetProperty("type", out JsonElement type) || root.TryGetProperty("isSidechain", out JsonElement side) && side.ValueKind == JsonValueKind.True)
            {
                return null;
            }

            if (type.GetString() == "assistant")
            {
                return (id, false, !IsApiError(root), false);
            }

            if (type.GetString() == "system")
            {
                return root.TryGetProperty("subtype", out JsonElement subtype) && subtype.GetString() == "compact_boundary" ? (id, false, false, true) : null;
            }

            bool prompt = type.GetString() == "user" && !IsOwn(root) && root.TryGetProperty("message", out JsonElement message) && message.TryGetProperty("content", out JsonElement content) && (content.ValueKind == JsonValueKind.String ? Given(content.GetString()) is not null : content.ValueKind == JsonValueKind.Array && content.EnumerateArray().Any(block => Kind(block) == "text" && Given(Value(block, "text")) is not null));
            return prompt ? (id, true, false, false) : null;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private PromptEngineEvent Event(PromptEvent output)
        => new() { Kind = PromptEngineEventKind.Event, Event = output };

    private string? Kind(JsonElement block)
        => block.ValueKind == JsonValueKind.Object && block.TryGetProperty("type", out JsonElement kind) ? kind.GetString() : null;

    private IReadOnlyList<PromptEngineEvent> Blocks(JsonElement content)
    {
        List<PromptEngineEvent> events = [];
        List<string> texts = [];

        void Flush()
        {
            if (texts.Count > 0)
            {
                events.Add(new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = string.Join("\n\n", texts) });
                texts.Clear();
            }
        }

        foreach (JsonElement block in content.EnumerateArray())
        {
            switch (Kind(block))
            {
                case "text" when block.TryGetProperty("text", out JsonElement text) && !string.IsNullOrWhiteSpace(text.GetString()):
                    texts.Add(text.GetString()!);
                    break;
                case "tool_use":
                    Flush();
                    events.Add(Event(Call(block)));
                    break;
            }
        }

        Flush();
        return events;
    }

    private PromptToolCallEvent Call(JsonElement block)
    {
        string name = block.TryGetProperty("name", out JsonElement found) ? found.GetString() ?? string.Empty : string.Empty;
        string[] parts = name.StartsWith("mcp__", StringComparison.Ordinal) ? name.Split("__", 3) : [];

        // Its own web search is reported as the search of every provider is.
        if (name == "WebSearch")
        {
            parts = ["mcp", "liveai", "search_web"];
        }

        return new PromptToolCallEvent
        {
            Id = block.TryGetProperty("id", out JsonElement id) ? id.GetString() ?? string.Empty : string.Empty,
            Server = parts.Length == 3 ? parts[1] : null,
            Name = parts.Length == 3 ? parts[2] : name,
            Input = (block.TryGetProperty("input", out JsonElement input) ? input : default).AsInput()
        };
    }

    private PromptEngineEvent Result(JsonElement block)
        => Event(new PromptToolResultEvent
        {
            Id = block.TryGetProperty("tool_use_id", out JsonElement id) ? id.GetString() ?? string.Empty : string.Empty,
            Output = block.TryGetProperty("content", out JsonElement content) ? Text(content) : string.Empty,
            IsError = block.TryGetProperty("is_error", out JsonElement error) && error.ValueKind == JsonValueKind.True
        });

    private string Text(JsonElement content)
        => content.ValueKind switch
        {
            JsonValueKind.String => content.GetString() ?? string.Empty,
            JsonValueKind.Array => string.Join("\n", content.EnumerateArray().Where(part => Kind(part) == "text").Select(part => part.GetProperty("text").GetString()).Where(text => !IsImagePath(content, text))),
            _ => string.Empty
        };

    // Claude Code adds where it keeps its copy of each image of a tool's result.
    private bool IsImagePath(JsonElement content, string? text)
        => text is not null && text.StartsWith("[Image: source: ", StringComparison.Ordinal) && text.EndsWith(']') && content.EnumerateArray().Any(part => Kind(part) == "image");

    private IReadOnlyList<PromptWindow>? Windows(JsonElement info)
    {
        if (!info.TryGetProperty("unifiedWindows", out JsonElement windows) || windows.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        windows.TryGetProperty("five_hour", out JsonElement session);
        windows.TryGetProperty("seven_day", out JsonElement week);

        DateTimeOffset readAt = DateTimeOffset.UtcNow;
        List<PromptWindow> found = [];

        if (Fraction(session) is { } now)
        {
            found.Add(new PromptWindow { Name = "Session", Used = now, Length = TimeSpan.FromHours(5), ReadAt = readAt, ResetsAt = Reset(session) });
        }

        if (Fraction(week) is { } all)
        {
            found.Add(new PromptWindow { Name = "Week", Used = all, Length = TimeSpan.FromDays(7), ReadAt = readAt, ResetsAt = Reset(week) });
        }

        return found;
    }

    private double? Fraction(JsonElement window)
        => window.ValueKind == JsonValueKind.Object && window.TryGetProperty("utilization", out JsonElement used) && used.ValueKind == JsonValueKind.Number ? used.GetDouble() : null;

    private DateTimeOffset? Reset(JsonElement window)
        => window.ValueKind == JsonValueKind.Object && window.TryGetProperty("resetsAt", out JsonElement at) && at.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeSeconds(at.GetInt64()) : null;

    private PromptUsage? Usage(JsonElement result)
    {
        if (!result.TryGetProperty("usage", out JsonElement usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new PromptUsage
        {
            InputTokens = Count(usage, "input_tokens") + Count(usage, "cache_creation_input_tokens"),
            CachedInputTokens = Count(usage, "cache_read_input_tokens"),
            OutputTokens = Count(usage, "output_tokens")
        };
    }

    private long Count(JsonElement usage, string name)
        => usage.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;

    // What a stored line holds of the conversation, block by block, with what has no entry of its own too, for what the blocks around it are told by.
    private IReadOnlyList<(string Kind, string? Message, PromptHistoryEntry? Entry, string? Thought)> Stored(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            string? type = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out JsonElement kind) ? kind.GetString() : null;

            if (type == "attachment")
            {
                return [.. Queued(root).Select(queued => ("input", (string?)null, queued, (string?)null))];
            }

            if (type is not ("user" or "assistant") || IsApiError(root) || (type == "user" && IsOwn(root)) || root.TryGetProperty("isSidechain", out JsonElement side) && side.ValueKind == JsonValueKind.True || root.TryGetProperty("isMeta", out JsonElement meta) && meta.ValueKind == JsonValueKind.True || !root.TryGetProperty("message", out JsonElement message) || !message.TryGetProperty("content", out JsonElement content))
            {
                return [];
            }

            DateTimeOffset? time = root.TryGetProperty("timestamp", out JsonElement stamp) && stamp.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(stamp.GetString(), out DateTimeOffset parsed) ? parsed : null;
            bool user = type == "user";
            string? id = user ? null : Value(message, "id");

            if (content.ValueKind == JsonValueKind.String)
            {
                return (user ? Given(content.GetString()) : content.GetString()) is { Length: > 0 } plain ? [("text", id, new PromptHistoryEntry { Event = Said(user, plain), Time = time, Point = default }, null)] : [];
            }

            return [.. content.EnumerateArray().Select(block => (Kind(block) ?? string.Empty, id, Entry(block, user, time), Kind(block) == "thinking" && Value(block, "thinking") is { Length: > 0 } thought ? thought : null))];
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return [];
        }
    }

    // What was given while the AI worked, which is a list of blocks when it came with notes or files.
    private IReadOnlyList<PromptHistoryEntry?> Queued(JsonElement root)
    {
        if (root.TryGetProperty("isSidechain", out JsonElement side) && side.ValueKind == JsonValueKind.True || !root.TryGetProperty("attachment", out JsonElement attachment) || Value(attachment, "type") != "queued_command" || !attachment.TryGetProperty("prompt", out JsonElement prompt))
        {
            return [];
        }

        DateTimeOffset? time = DateTimeOffset.TryParse(Value(attachment, "timestamp") ?? Value(root, "timestamp"), out DateTimeOffset parsed) ? parsed : null;

        return prompt.ValueKind switch
        {
            JsonValueKind.String => Given(prompt.GetString()) is { } text ? [new PromptHistoryEntry { Event = new PromptInputEvent { Text = text }, Time = time, Point = default }] : [],
            JsonValueKind.Array => [.. prompt.EnumerateArray().Select(block => Entry(block, true, time))],
            _ => []
        };
    }

    // Lines in the name of the user that nobody gave: the summary of a compaction, an interruption, and a command of the tool with what it printed.
    private bool IsOwn(JsonElement root)
        => IsTrue(root, "isCompactSummary") || IsTrue(root, "isVisibleInTranscriptOnly") || IsTrue(root, "interruptedByCancel")
            || !root.TryGetProperty("promptSource", out _) && root.TryGetProperty("message", out JsonElement message) && Value(message, "content") is { } text && (text.StartsWith("<command-name>", StringComparison.Ordinal) || text.StartsWith("<local-command-", StringComparison.Ordinal));

    private bool IsTrue(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    // What the user gave of a stored text, without the notes of the application.
    private string? Given(string? text)
        => text is null || interruptions.Contains(text) || hosted.Strip(text) is not { } said || string.IsNullOrWhiteSpace(said) ? null : said;

    private PromptEvent Said(bool user, string text)
        => user ? new PromptInputEvent { Text = text } : new PromptMessageEvent { Text = text };

    private PromptHistoryEntry? Entry(JsonElement block, bool user, DateTimeOffset? time)
        => Kind(block) switch
        {
            "text" when (user ? Given(Value(block, "text")) : Value(block, "text")) is { } text && !string.IsNullOrWhiteSpace(text) => new PromptHistoryEntry { Event = Said(user, text), Time = time, Point = default },
            "tool_use" => new PromptHistoryEntry { Event = Call(block), Time = time, Point = default },
            "tool_result" => new PromptHistoryEntry
            {
                Event = new PromptToolResultEvent
                {
                    Id = block.TryGetProperty("tool_use_id", out JsonElement id) ? id.GetString() ?? string.Empty : string.Empty,
                    Output = block.TryGetProperty("content", out JsonElement content) ? Text(content) : string.Empty,
                    IsError = block.TryGetProperty("is_error", out JsonElement failed) && failed.ValueKind == JsonValueKind.True
                },
                Time = time,
                Point = default
            },
            "image" or "document" => new PromptHistoryEntry { Event = Said(user, $"[{Kind(block)}]"), Time = time, Point = default },
            _ => null
        };

    private ProcessStartInfo Start(PromptEngineStart given, bool persistent)
    {
        ProcessStartInfo start = NewStart(given.WorkingFolder);
        bool guarded = given.IsSandboxed || given.IsUntrusted;
        string[] sources = guarded ? ["--setting-sources", "user", "--add-dir", memory.Prepare(given.WorkingFolder)] : [];

        if (given.Schema is { } asked && !IsWindows && Encoding.UTF8.GetByteCount(asked.GetRawText()) >= 128 * 1024)
        {
            throw TooLong();
        }

        foreach (string argument in (string[])["-p", .. persistent ? (string[])["--input-format", "stream-json", "--replay-user-messages"] : [], "--output-format", "stream-json", "--verbose", .. given.IsDetailReported ? (string[])["--include-partial-messages"] : [], "--thinking-display", "summarized", .. given.Model is { } model ? (string[])["--model", model] : [], .. given.Settings.TryGetValue("effort", out string? effort) ? (string[])["--effort", effort] : [], .. Sources(given), .. sources, .. string.IsNullOrWhiteSpace(given.Instructions) ? [] : (string[])["--append-system-prompt-file", given.Folder.Write("instructions.md", given.Instructions)], .. given.Schema is { } schema ? (string[])["--json-schema", schema.GetRawText()] : [], .. Servers(given), .. Access(given.Search), .. Resume(given)])
        {
            start.ArgumentList.Add(argument);
        }

        // Windows takes 32767 characters for the whole command line, in which every quote is escaped.
        if (given.Schema is not null && IsWindows && command.Length + start.ArgumentList.Sum(argument => argument.Length + argument.Count(letter => letter is '"' or '\\') + 3) > 32_000)
        {
            throw TooLong();
        }

        Configure(start, given.ApiKey);

        if (guarded)
        {
            start.Environment["CLAUDE_CODE_ADDITIONAL_DIRECTORIES_CLAUDE_MD"] = "1";
            confinement.RefuseBareRepositories(start);
        }

        if (given.IsUntrusted)
        {
            // Claude Code keeps the programs a repository's settings name from running in the git calls it makes today; without git none can.
            confinement.BlockGit(start);
        }

        foreach (PromptEngineServer server in given.Servers)
        {
            if (server.BearerTokenVariable is { } variable && server.BearerToken is { } token)
            {
                start.Environment[variable] = token;
                start.Environment["MCP_TOOL_TIMEOUT"] = "3700000";
            }
        }

        return start;
    }

    private PromptException TooLong()
        => new(new PromptFailure { Kind = PromptFailureKind.InvalidRequest, Message = "The schema of the answer is too long for Claude Code, which only takes one on its command line.", Code = "schema_too_long", IsRetryable = false });

    private string[] Resume(PromptEngineStart start)
        => start.AiSessionId is { } id ? ["--resume", id, "--system-prompt-snapshot", "off"] : start.ForkedFrom is { } origin ? ["--resume", origin, .. start.ForkedAt is { } at ? (string[])["--resume-session-at", at] : [], "--fork-session", "--system-prompt-snapshot", "off"] : [];

    private string[] Access(bool search)
        => ["--permission-mode", "dontAsk", "--tools", search ? "WebSearch" : string.Empty];

    // The strict way leaves the connectors out with everything else, so with some only what is listed is let in instead.
    private string[] Sources(PromptEngineStart start)
        => Connectors.Count == 0 ? ["--strict-mcp-config"] : ["--settings", (connected ?? throw new InvalidOperationException("Claude Code was not prepared, so its connectors are not known.")).Settings(start.Servers)];

    private string[] Servers(PromptEngineStart start)
    {
        List<string> allowed = [.. start.Servers.SelectMany(server => server.Tools is { } names ? names.Select(name => $"mcp__{server.Name}__{name}") : [$"mcp__{server.Name}"]), .. Connectors.Count > 0 && connected is { } access ? access.Tools : []];

        if (start.Search)
        {
            allowed.Add("WebSearch");
        }

        List<string> arguments = [];

        if (start.Servers.Count > 0)
        {
            arguments.AddRange(["--mcp-config", start.Folder.Write("servers.json", McpConfig(start.Servers))]);
        }

        if (allowed.Count > 0)
        {
            arguments.AddRange(["--allowedTools", string.Join(',', allowed)]);
        }

        return [.. arguments];
    }

    private JsonNode Block(PromptAttachment attachment)
        => new JsonObject
        {
            ["type"] = attachment.MediaType.IsImage() ? "image" : "document",
            ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = attachment.MediaType, ["data"] = Convert.ToBase64String(attachment.Content.Span) }
        };

    private string McpConfig(IReadOnlyList<PromptEngineServer> given)
    {
        JsonObject servers = [];

        foreach (PromptEngineServer server in given)
        {
            servers[server.Name] = server.Url is { } url ? Remote(url, server) : Local(server);
        }

        return new JsonObject { ["mcpServers"] = servers }.ToJsonString();
    }

    private JsonObject Remote(string url, PromptEngineServer server)
    {
        JsonObject remote = new() { ["type"] = "http", ["url"] = url };

        JsonObject headers = new(server.Headers.Select(header => KeyValuePair.Create<string, JsonNode?>(header.Key, JsonValue.Create(header.Value))));

        if (server.BearerTokenVariable is { } variable)
        {
            headers["Authorization"] = $"Bearer ${{{variable}}}";
        }

        if (headers.Count > 0)
        {
            remote["headers"] = headers;
        }

        // Claude Code ends a call to an HTTP server after 5 silent minutes, whatever MCP_TOOL_TIMEOUT says.
        if (server.BearerToken is not null)
        {
            remote["timeout"] = 3_700_000;
        }

        return remote;
    }

    private JsonObject Local(PromptEngineServer server)
        => new()
        {
            ["type"] = "stdio",
            ["command"] = server.Command,
            ["args"] = new JsonArray([.. server.Arguments.Select(argument => (JsonNode?)JsonValue.Create(argument))]),
            ["env"] = new JsonObject(server.EnvironmentVariables.Select(entry => KeyValuePair.Create<string, JsonNode?>(entry.Key, JsonValue.Create(entry.Value))))
        };

    private PromptFailure Failure(JsonElement result)
    {
        int? status = result.TryGetProperty("api_error_status", out JsonElement given) && given.ValueKind == JsonValueKind.Number && given.TryGetInt32(out int number) ? number : null;
        string? terminal = Value(result, "terminal_reason");
        PromptFailureKind kind = status switch
        {
            401 => PromptFailureKind.Authentication,
            429 => PromptFailureKind.RateLimit,
            503 or 529 => PromptFailureKind.Overloaded,
            _ when terminal == "prompt_too_long" => PromptFailureKind.ContextFull,
            _ when Value(result, "stop_reason") == "refusal" => PromptFailureKind.Refused,
            400 or 404 or 413 or 422 => PromptFailureKind.InvalidRequest,
            _ => PromptFailureKind.Unknown
        };

        return new PromptFailure { Kind = kind, Message = Message(result, "result"), Code = terminal ?? Value(result, "subtype"), IsRetryable = kind.IsRetryable };
    }

    private string Message(JsonElement result, string property)
    {
        if (Value(result, property) is { } text && !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (result.TryGetProperty("errors", out JsonElement list) && list.ValueKind == JsonValueKind.Array && string.Join("\n", list.EnumerateArray().Select(item => item.GetString())) is { Length: > 0 } joined)
        {
            return joined;
        }

        return "Claude Code failed.";
    }

    private PromptRetryEvent Retry(JsonElement root)
    {
        int? status = root.TryGetProperty("error_status", out JsonElement given) && given.ValueKind == JsonValueKind.Number && given.TryGetInt32(out int number) ? number : null;
        string? code = Value(root, "error");
        PromptFailureKind kind = status switch
        {
            // No status means no answer at all.
            null => PromptFailureKind.Connection,
            401 => PromptFailureKind.Authentication,
            429 => PromptFailureKind.RateLimit,
            503 or 529 => PromptFailureKind.Overloaded,
            _ => PromptFailureKind.Unknown
        };

        return new PromptRetryEvent
        {
            Attempt = root.TryGetProperty("attempt", out JsonElement attempt) && attempt.TryGetInt32(out int count) ? count : 1,
            MostAttempts = root.TryGetProperty("max_retries", out JsonElement most) && most.ValueKind == JsonValueKind.Number && most.TryGetInt32(out int limit) ? limit : null,
            Delay = root.TryGetProperty("retry_delay_ms", out JsonElement delay) && delay.ValueKind == JsonValueKind.Number ? TimeSpan.FromMilliseconds(delay.GetDouble()) : null,
            Failure = new PromptFailure { Kind = kind, Message = $"A request to the model failed{(status is null ? string.Empty : $" with status {status}")}{(code is null or "unknown" ? string.Empty : $" ({code})")}.", Code = code, IsRetryable = kind.IsRetryable }
        };
    }

    private bool IsApiError(JsonElement root)
        => root.TryGetProperty("is_api_error_message", out JsonElement error) && error.ValueKind == JsonValueKind.True
            || root.TryGetProperty("isApiErrorMessage", out JsonElement stored) && stored.ValueKind == JsonValueKind.True
            || Value(root, "local_command_source")?.StartsWith("<local-command-stderr>", StringComparison.Ordinal) == true;

    private string? Value(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
