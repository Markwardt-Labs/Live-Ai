namespace Markwardt.LiveAi;

/// <summary>
/// GitHub Copilot, driven through <c>copilot --headless --stdio</c>, which holds the conversation as a session that is spoken to in JSON-RPC.
/// </summary>
/// <param name="command">The command that starts Copilot.</param>
/// <param name="configFolder">The folder Copilot keeps its state in, or <see langword="null" /> for <c>COPILOT_HOME</c> or <c>.copilot</c> in the user's home folder. Copilot is started with a folder of the library's inside it.</param>
internal sealed class CopilotEngine(string command = "copilot", string? configFolder = null) : IPromptEngine
{
    private readonly ITurnRunner turns = new TurnRunner();

    private readonly ICopilotHome homes = new CopilotHome();

    private readonly IConfinement confinement = new Confinement();

    private readonly IStrictSchema strict = new StrictSchema();

    private readonly ResultLimit results = new();

    private readonly PromptNotices notices = new();

    private readonly ConcurrentDictionary<string, PromptModel> known = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, bool> structured = new(StringComparer.Ordinal);

    private readonly string userHome = configFolder ?? Environment.GetEnvironmentVariable("COPILOT_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot");

    private IPromptToolVersion? version;

    private string Sessions => Path.Combine(homes.Folder(userHome), "session-state");

    /// <summary>
    /// Gets the variable that hands the token to Copilot, which is kept from the programs it starts.
    /// </summary>
    internal string TokenVariable => "LIVEAI_COPILOT_TOKEN";

    /// <summary>
    /// Gets the variables of the application that Copilot is not given.
    /// </summary>
    internal IToolVariables Variables { get; init; } = new CopilotVariables();

    /// <summary>
    /// Gets whether the folder is an account other than the machine's own, which is not to run on the sign-in of the GitHub command line when it has none.
    /// </summary>
    internal bool IsNamedAccount { get; init; }

    /// <summary>
    /// Gets the address of an OpenAI compatible server whose model is used in place of GitHub's, or <see langword="null" />. It is how the installed Copilot is tested without an account.
    /// </summary>
    internal Uri? ModelServer { get; init; }

    /// <summary>
    /// Gets the names of the models of the <see cref="ModelServer" />.
    /// </summary>
    internal IReadOnlyList<string> ServerModels { get; init; } = ["fake-model"];

    /// <summary>
    /// Gets what names a new session. A replay of a recording names it as the recording did.
    /// </summary>
    internal Func<string> NewSessionId { get; init; } = () => Guid.NewGuid().ToString();

    /// <summary>
    /// Gets how long a listing of the models or a read of the limits waits for the tool.
    /// </summary>
    internal TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public string Identifier => "GitHub Copilot";

    /// <inheritdoc />
    public PromptProvider Provider => PromptProvider.Copilot;

    /// <inheritdoc />
    public bool CanPersist => true;

    /// <inheritdoc />
    public bool SchemaPerTurn => true;

    /// <inheritdoc />
    public bool NeedsFiles => false;

    /// <inheritdoc />
    public bool TestsThroughProcess => true;

    /// <inheritdoc />
    public PromptToolSupport? Support { get; } = new() { Lowest = new(1, 0, 129), Tested = new(1, 0, 129) };

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels { get; init; }

    /// <inheritdoc />
    public IReadOnlyList<PromptModel> FallbackModels { get; } = [new PromptModel { Id = "auto", Name = "Auto", CallsTools = true, Settings = [] }];

    /// <summary>
    /// Gets the note for a prompt that follows an interrupted one.
    /// </summary>
    internal string Interrupted => "The user interrupted your work on the previous request before it was finished. Do not go back to that request unless you are asked to.";

    /// <summary>
    /// Gets the notice for a compaction.
    /// </summary>
    internal string Compacting => notices.Compacting;

    /// <inheritdoc />
    public Task<Version?> ReadVersion(bool fresh = false, CancellationToken cancellation = default)
        => (version ??= new PromptToolVersion(Identifier, () =>
        {
            ProcessStartInfo start = NewStart(Path.GetTempPath());
            start.ArgumentList.Add("--no-auto-update");
            start.ArgumentList.Add("--version");
            return start;
        })).Read(fresh, cancellation);

    /// <inheritdoc />
    public bool HasSession(string aiSessionId)
        => File.Exists(Events(aiSessionId));

    /// <inheritdoc />
    public string? FormatSchema(JsonElement schema)
        => strict.Format(schema);

    /// <inheritdoc />
    public bool Accepts(string mediaType)
        => mediaType.IsImage();

    // Copilot also serves models of other vendors, whose names say "pro" for another tier than the hints mean.
    /// <inheritdoc />
    public bool IsPassedOver(PromptModel model)
        => !model.Id.StartsWith("claude-", StringComparison.Ordinal) && !model.Id.StartsWith("gpt-", StringComparison.Ordinal);

    /// <inheritdoc />
    public ProcessStartInfo CreateStart(PromptEngineStart start)
        => throw new NotSupportedException($"{Identifier} is driven through its server.");

    /// <inheritdoc />
    public IReadOnlyList<PromptEngineEvent> Parse(string line)
        => throw new NotSupportedException($"{Identifier} is driven through its server.");

    /// <inheritdoc />
    public ProcessStartInfo CreatePersistentStart(PromptEngineStart start)
    {
        ProcessStartInfo info = Server(start.WorkingFolder, start.ApiKey);

        if (start.IsUntrusted || start.IsSandboxed)
        {
            confinement.RefuseBareRepositories(info);
        }

        // Copilot looks for a repository by itself, and git runs the programs a repository's settings name, which an AI that only writes files could set.
        if (start.IsUntrusted || (start.IsSandboxed && !OperatingSystem.IsWindows()))
        {
            confinement.BlockGit(info);
        }

        return info;
    }

    /// <inheritdoc />
    public IPromptProcess Attach(Process process, PromptEngineStart start)
        => new CopilotProcess(this, process, start);

    /// <inheritdoc />
    public Task<PromptEngineStart> CreateTest(string? apiKey, CancellationToken cancellation = default)
        => Test(apiKey, cancellation);

    /// <inheritdoc />
    public async Task<ProcessStartInfo> CreateTestStart(string? apiKey, CancellationToken cancellation = default)
        => CreatePersistentStart(await Test(apiKey, cancellation));

    /// <inheritdoc />
    public async Task<PromptBranch> Branch(PromptEngineStart source, PromptHistoryPoint? at, CancellationToken cancellation = default)
    {
        if (source.AiSessionId is not { } origin)
        {
            return new PromptBranch();
        }

        if (!HasSession(origin))
        {
            throw new PromptException(PromptFailureKind.NotFound, $"The Copilot session {origin} to branch from was not found.", "conversation_missing");
        }

        JsonObject parameters = new() { ["sessionId"] = origin };

        // A branch ends before the event it names, which is the first prompt after the exchange.
        if (at is { } point && await NextPrompt(origin, point.Position, cancellation) is { } next)
        {
            parameters["toEventId"] = next;
        }

        JsonElement result = await Call(source.ApiKey, "sessions.fork", parameters, cancellation);
        return new PromptBranch { AiSessionId = Text(result, "sessionId") ?? throw new PromptException("Copilot did not report the session of the branch.") };
    }

    /// <inheritdoc />
    public Task DeleteSession(string aiSessionId, CancellationToken cancellation = default)
    {
        string folder = Path.Combine(Sessions, aiSessionId);

        if (IsSessionId(aiSessionId) && Directory.Exists(folder))
        {
            Directory.Delete(folder, true);

            if (Path.Combine(Sessions, ".session-operation-locks", $"{aiSessionId}.lock") is { } held && File.Exists(held))
            {
                File.Delete(held);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptHistoryEntry> ReadHistory(string aiSessionId, PromptHistoryPoint? before = null, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        if (!HasSession(aiSessionId))
        {
            yield break;
        }

        using FileStream stream = new(Events(aiSessionId), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        await foreach ((long offset, string line) in new ReverseLineReader().Read(stream, before?.Position, cancellation))
        {
            PromptHistoryPoint point = new(offset);

            if (point.IsBefore(before) && Entry(line) is { } entry)
            {
                yield return entry with { Point = point };
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptModel>> GetModels(string? apiKey = null, CancellationToken cancellation = default)
    {
        if (ModelServer is not null)
        {
            return Keep([.. ServerModels.Select(name => new PromptModel { Id = name, Name = name, CallsTools = true, AcceptsImages = true, ContextLimit = 131072, MaxContextLimit = 131072, Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "medium", "high"], "medium")] })], _ => true);
        }

        try
        {
            JsonElement result = await Call(apiKey, "models.list", [], cancellation);

            if (!result.TryGetProperty("models", out JsonElement models) || models.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            Dictionary<string, bool> schemas = [];
            List<PromptModel> listed = [.. models.EnumerateArray().Where(model => Text(model, "id") is not null && Text(Member(model, "policy"), "state") != "disabled").Select(model => Model(model, schemas))];

            // Some plans may only let Copilot pick the model, and an account that is signed in can always do that.
            return listed.Count == 0 ? FallbackModels : Keep(Ordered(listed), model => schemas.GetValueOrDefault(model.Id));
        }
        catch (Exception exception) when (exception is PromptException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return [];
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptWindow>> GetWindows(CancellationToken cancellation = default)
    {
        IReadOnlyList<PromptWindow> windows = Windows(Member(await Call(null, "account.getQuota", [], cancellation), "quotaSnapshots"));
        return windows.Count > 0 ? windows : throw new PromptException("Copilot reported no limits for this account.");
    }

    /// <summary>
    /// Reads the limits out of the quotas of an account, leaving out those without a limit.
    /// </summary>
    /// <param name="snapshots">The quotas by name.</param>
    /// <returns>The windows, each of the month the quota is for.</returns>
    internal IReadOnlyList<PromptWindow> Windows(JsonElement snapshots)
    {
        if (snapshots.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;

        return [.. snapshots.EnumerateObject()
            .Where(entry => entry.Value.ValueKind == JsonValueKind.Object && !(entry.Value.TryGetProperty("isUnlimitedEntitlement", out JsonElement unlimited) && unlimited.ValueKind == JsonValueKind.True) && entry.Value.TryGetProperty("remainingPercentage", out JsonElement left) && left.ValueKind == JsonValueKind.Number)
            .Select(entry => new PromptWindow
            {
                Name = entry.Name switch { "premium_interactions" => "Month", "chat" => "Month (chat)", "completions" => "Month (completions)", _ => $"Month ({entry.Name})" },
                Scope = entry.Name switch { "premium_interactions" => null, _ => entry.Name },
                Used = Math.Clamp(1 - (entry.Value.GetProperty("remainingPercentage").GetDouble() / 100), 0, 1),
                Length = TimeSpan.FromDays(30),
                ReadAt = now,
                ResetsAt = DateTimeOffset.TryParse(Text(entry.Value, "resetDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset resets) ? resets : null
            })];
    }

    /// <summary>
    /// Gets what is known of a model that was listed.
    /// </summary>
    /// <param name="id">The model.</param>
    /// <returns>The model, or <see langword="null" />.</returns>
    internal PromptModel? Listed(string id)
        => known.GetValueOrDefault(id);

    /// <summary>
    /// Gets whether a model is given the schema of an answer, rather than asked for it in the prompt.
    /// </summary>
    /// <param name="id">The model.</param>
    /// <returns>Whether the model follows schemas.</returns>
    internal bool FollowsSchemas(string id)
        => structured.GetValueOrDefault(id);

    /// <summary>
    /// Describes the session a process creates or resumes, with everything Copilot would bring of its own switched off.
    /// </summary>
    /// <param name="start">What the process is started for.</param>
    /// <returns>The parameters, without the session and the model.</returns>
    internal JsonObject SessionParameters(PromptEngineStart start)
    {
        JsonObject servers = [];

        foreach (PromptEngineServer server in start.Servers)
        {
            servers[server.Name] = Entry(server);
        }

        JsonObject sections = [];

        foreach (string section in (string[])["identity", "tone", "tool_efficiency", "environment_context", "code_change_rules", "guidelines", "tool_instructions", "runtime_instructions"])
        {
            sections[section] = new JsonObject { ["action"] = "remove" };
        }

        sections["last_instructions"] = new JsonObject { ["action"] = "replace", ["content"] = start.Instructions };

        JsonObject parameters = new()
        {
            ["clientName"] = "Markwardt.LiveAi",
            ["workingDirectory"] = start.WorkingFolder,
            ["streaming"] = start.IsDetailReported,
            ["availableTools"] = new JsonArray("mcp:*"),
            ["disabledMcpServers"] = new JsonArray("github-mcp-server", "githubiq"),
            ["mcpServers"] = servers,
            ["envValueMode"] = "direct",
            ["systemMessage"] = new JsonObject { ["mode"] = "customize", ["sections"] = sections },
            ["requestPermission"] = true,
            ["requestUserInput"] = false,
            ["requestElicitation"] = false,
            ["requestExitPlanMode"] = false,
            ["requestAutoModeSwitch"] = false,
            ["hooks"] = false,
            ["enableConfigDiscovery"] = false,
            ["enableFileHooks"] = false,
            ["enableHostGitOperations"] = false,
            ["enableSessionStore"] = false,
            ["enableSkills"] = false,
            ["enableOnDemandInstructionDiscovery"] = false,
            ["enableSessionTelemetry"] = false,
            ["enableManagedSettings"] = true,
            ["memory"] = new JsonObject { ["enabled"] = false },
            ["customAgentsLocalOnly"] = true,
            ["skipEmbeddingRetrieval"] = true,
            ["embeddingCacheStorage"] = "in-memory",
            ["mcpOAuthTokenStorage"] = "in-memory",

            // A long result is left whole: the library cuts results itself.
            ["largeOutput"] = new JsonObject { ["enabled"] = false, ["maxSizeBytes"] = results.ToolUnits }
        };

        if (ModelServer is { } address)
        {
            parameters["inference"] = new JsonObject
            {
                ["providers"] = new JsonArray(new JsonObject { ["name"] = "liveai", ["type"] = "openai", ["wireApi"] = "completions", ["baseUrl"] = address.AbsoluteUri.TrimEnd('/'), ["apiKey"] = "sk-fake" }),
                ["models"] = new JsonArray([.. ServerModels.Select(name => new JsonObject { ["id"] = name, ["provider"] = "liveai", ["capabilities"] = new JsonObject { ["supports"] = new JsonObject { ["vision"] = true } } })])
            };
        }

        return parameters;
    }

    /// <summary>
    /// Writes the name of a model as a session takes it.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <returns>The name.</returns>
    internal string Qualified(string model)
        => ModelServer is null ? model : $"liveai/{model}";

    /// <summary>
    /// Tells whether instruction files of a folder lead out of it, which Copilot would follow to any file of this computer.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Whether one does.</returns>
    internal bool LeadsOut(string folder)
    {
        DiskStore store = DiskStore.Open(folder);
        IEnumerable<string> names = ["AGENTS.md", "CLAUDE.md", "GEMINI.md", ".claude/CLAUDE.md", ".github/copilot-instructions.md", .. Instructions(folder)];

        foreach (string name in names)
        {
            try
            {
                _ = store.Resolve(name);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Tells whether the latest prompt of a session ended by being interrupted.
    /// </summary>
    /// <param name="aiSessionId">The session.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>Whether it did.</returns>
    internal async Task<bool> WasInterrupted(string aiSessionId, CancellationToken cancellation = default)
    {
        if (!HasSession(aiSessionId))
        {
            return false;
        }

        using FileStream stream = new(Events(aiSessionId), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        await foreach ((_, string line) in new ReverseLineReader().Read(stream, null, cancellation))
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(line);

                string? type = Text(document.RootElement, "type");

                if (type is "abort" or "user.message")
                {
                    return type == "abort";
                }
            }
            catch (JsonException)
            {
            }
        }

        return false;
    }

    /// <summary>
    /// Deletes the stored session of a process whose conversation is not to be kept.
    /// </summary>
    /// <param name="aiSessionId">The session.</param>
    internal void Discard(string aiSessionId)
    {
        try
        {
            _ = DeleteSession(aiSessionId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private IEnumerable<string> Instructions(string folder)
    {
        string instructions = Path.Combine(folder, ".github", "instructions");

        try
        {
            return Directory.Exists(instructions) ? [.. Directory.EnumerateFiles(instructions, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None }).Select(path => Path.GetRelativePath(folder, path))] : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [".github/instructions"];
        }
    }

    private async Task<PromptEngineStart> Test(string? apiKey, CancellationToken cancellation)
    {
        IReadOnlyList<PromptModel> models = await GetModels(apiKey, cancellation);
        PromptModel cheapest = models.FirstOrDefault(model => model.Id.CapabilityOf() == PromptCapability.Fast) ?? models.FirstOrDefault() ?? FallbackModels[0];
        return new PromptEngineStart { Model = cheapest.Id, Settings = cheapest.Lowest(), WorkingFolder = Path.GetTempPath(), ApiKey = apiKey, Instructions = string.Empty, IsEphemeral = true };
    }

    private IReadOnlyList<PromptModel> Keep(IReadOnlyList<PromptModel> models, Func<PromptModel, bool> follows)
    {
        foreach (PromptModel model in models)
        {
            known[model.Id] = model;
            structured[model.Id] = follows(model);
        }

        return models;
    }

    // The first of the models a capability matches is the one chosen, so the newest of a kind comes first.
    private IReadOnlyList<PromptModel> Ordered(IReadOnlyList<PromptModel> models)
        => [.. models.OrderBy(model => model.Id.StartsWith("claude-", StringComparison.Ordinal) ? 0 : model.Id.StartsWith("gpt-", StringComparison.Ordinal) ? 1 : 2)
            .ThenByDescending(model => Number(model.Id), Comparer<string>.Create((left, right) => left.CompareVersion(right)))];

    private string Number(string id)
        => Regex.Match(id, @"\d+(\.\d+)*", RegexOptions.CultureInvariant).Value;

    private PromptModel Model(JsonElement model, Dictionary<string, bool> schemas)
    {
        string id = Text(model, "id")!;
        JsonElement capabilities = Member(model, "capabilities");
        JsonElement supports = Member(capabilities, "supports");
        JsonElement limits = Member(capabilities, "limits");
        string[] efforts = model.TryGetProperty("supportedReasoningEfforts", out JsonElement levels) && levels.ValueKind == JsonValueKind.Array ? [.. levels.EnumerateArray().Select(level => level.GetString()).OfType<string>()] : [];
        string? preferred = Text(model, "defaultReasoningEffort");
        schemas[id] = Flag(supports, "structured_outputs") == true;

        return new PromptModel
        {
            Id = id,
            Name = Text(model, "name"),
            AcceptsImages = Flag(supports, "vision"),
            CallsTools = Flag(supports, "toolCalls"),
            ContextLimit = Count(limits, "max_prompt_tokens") ?? Count(limits, "max_context_window_tokens"),
            MaxContextLimit = Count(limits, "max_context_window_tokens"),
            Settings = efforts.Length == 0 ? [] : [PromptModelSetting.Choose("effort", "Effort", efforts, preferred is not null && efforts.Contains(preferred) ? preferred : null)]
        };
    }

    private JsonObject Entry(PromptEngineServer server)
    {
        JsonObject entry = new() { ["tools"] = new JsonArray("*"), ["timeout"] = 3_700_000 };

        if (server.Url is { } url)
        {
            entry["type"] = "http";
            entry["url"] = url;

            // The session is handed over on the input of the process, so neither these nor the token are on a command line.
            JsonObject headers = new(server.Headers.Select(header => KeyValuePair.Create(header.Key, (JsonNode?)JsonValue.Create(header.Value))));

            if ((server.BearerToken ?? (server.BearerTokenVariable is { } variable ? Environment.GetEnvironmentVariable(variable) : null)) is { } token)
            {
                headers["Authorization"] = $"Bearer {token}";
            }

            if (headers.Count > 0)
            {
                entry["headers"] = headers;
            }
        }
        else
        {
            entry["type"] = "local";
            entry["command"] = server.Command;
            entry["args"] = new JsonArray([.. server.Arguments.Select(argument => (JsonNode?)JsonValue.Create(argument))]);
            entry["env"] = new JsonObject(server.EnvironmentVariables.Select(variable => KeyValuePair.Create(variable.Key, (JsonNode?)JsonValue.Create(variable.Value))));
        }

        return entry;
    }

    private ProcessStartInfo NewStart(string workingDirectory)
    {
        ProcessStartInfo start = new(command) { WorkingDirectory = workingDirectory };
        Variables.Remove(start);
        start.Environment["COPILOT_AUTO_UPDATE"] = "false";
        return start;
    }

    private ProcessStartInfo Server(string workingDirectory, string? apiKey)
    {
        ProcessStartInfo start = NewStart(workingDirectory);

        foreach (string argument in (string[])["--headless", "--stdio", "--no-auto-update", "--log-level", "error", "--disable-builtin-mcps"])
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["COPILOT_HOME"] = homes.Prepare(userHome);

        if (IsNamedAccount)
        {
            confinement.BlockGitHub(start);
        }

        if (apiKey is not null)
        {
            foreach (string argument in (string[])["--auth-token-env", TokenVariable, "--no-auto-login", $"--secret-env-vars={TokenVariable}"])
            {
                start.ArgumentList.Add(argument);
            }

            start.Environment[TokenVariable] = apiKey;
        }

        return start;
    }

    // One request to a server that is started for it.
    private async Task<JsonElement> Call(string? apiKey, string method, JsonObject parameters, CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(CallTimeout);
        PromptEngineStart given = new() { WorkingFolder = Path.GetTempPath(), ApiKey = apiKey, Instructions = string.Empty };

        try
        {
            await using ICopilotProcess process = (ICopilotProcess)turns.Open(this, Server(given.WorkingFolder, apiKey), given);
            return await process.Call(method, parameters, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new PromptException($"{Identifier} did not answer a request in time.");
        }
    }

    private string Events(string aiSessionId)
        => Path.Combine(Sessions, IsSessionId(aiSessionId) ? aiSessionId : "unknown", "events.jsonl");

    private bool IsSessionId(string id)
        => id.Length > 0 && id.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_');

    private async Task<string?> NextPrompt(string aiSessionId, long position, CancellationToken cancellation = default)
    {
        foreach ((long offset, string line) in await new ForwardLineReader().Read(Events(aiSessionId), cancellation))
        {
            if (offset <= position)
            {
                continue;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;

                // Input that joined running work belongs to its exchange.
                if (Text(root, "type") == "user.message" && Text(Member(root, "data"), "delivery") != "steering")
                {
                    return Text(root, "id");
                }
            }
            catch (JsonException)
            {
            }
        }

        return null;
    }

    private PromptHistoryEntry? Entry(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (Member(root, "data") is not { ValueKind: JsonValueKind.Object } data || Text(root, "agentId") is not null)
            {
                return null;
            }

            PromptEvent? happened = Text(root, "type") switch
            {
                "user.message" when Text(data, "source") is null or "user" && !IsReminder(data) => new PromptInputEvent { Text = Text(data, "content") ?? string.Empty },
                "assistant.message" when !string.IsNullOrWhiteSpace(Text(data, "content")) => new PromptMessageEvent { Text = Text(data, "content")! },
                "tool.execution_start" => ToolCall(data).Unified(),
                "tool.execution_complete" => ToolResult(data),
                _ => null
            };

            return happened is null ? null : new PromptHistoryEntry { Event = happened, Time = DateTimeOffset.TryParse(Text(root, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset time) ? time : null, Point = default };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the call of a tool from the data of its start.
    /// </summary>
    /// <param name="data">The data.</param>
    /// <returns>The call.</returns>
    internal PromptToolCallEvent ToolCall(JsonElement data)
        => new()
        {
            Id = Text(data, "toolCallId") ?? string.Empty,
            Server = Text(data, "mcpServerName"),
            Name = Text(data, "mcpToolName") ?? Text(data, "toolName") ?? string.Empty,
            Input = (data.TryGetProperty("arguments", out JsonElement arguments) ? arguments : default).AsInput()
        };

    /// <summary>
    /// Reads the result of a tool from the data of its completion.
    /// </summary>
    /// <param name="data">The data.</param>
    /// <returns>The result.</returns>
    internal PromptToolResultEvent ToolResult(JsonElement data)
    {
        bool failed = Flag(data, "success") == false;
        JsonElement result = Member(data, "result");
        string output = Text(result, "content") ?? Text(Member(data, "error"), "message") ?? string.Empty;
        return new PromptToolResultEvent { Id = Text(data, "toolCallId") ?? string.Empty, Output = output, IsError = failed };
    }

    // A note sent into running work alone shows nothing of the user's.
    private bool IsReminder(JsonElement data)
        => Text(data, "delivery") == "steering" && (Text(data, "content") is not { } content || content.StartsWith("Note from the host application: ", StringComparison.Ordinal));

    private JsonElement Member(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : default;

    private string? Text(JsonElement element, string name)
        => Member(element, name) is { ValueKind: JsonValueKind.String } value && value.GetString() is { Length: > 0 } text ? text : null;

    private bool? Flag(JsonElement element, string name)
        => Member(element, name).ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };

    private int? Count(JsonElement element, string name)
        => Member(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int count) ? count : null;
}
