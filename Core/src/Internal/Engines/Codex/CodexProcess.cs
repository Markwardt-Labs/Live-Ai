namespace Markwardt.LiveAi;

/// <summary>
/// A <c>codex app-server</c> process, which holds the conversation as a thread and is spoken to in JSON-RPC lines. Every prompt is a turn of the thread, and the model, the effort and the schema of the answer are given with each one, so they change without a new process.
/// </summary>
/// <param name="engine">Reads the items the process reports.</param>
/// <param name="process">The started process, whose streams are redirected.</param>
/// <param name="start">What the process was started for: its engine session is the thread to resume, and its instructions are what the AI is told about its tools together with the instructions of the user, which the thread is started with.</param>
internal sealed class CodexProcess(CodexEngine engine, Process process, PromptEngineStart start) : IPromptProcess
{
    private readonly IProcessHost host = new ProcessHost(engine.Identifier, process);

    private readonly ITurnTracker turn = new TurnTracker();

    private readonly ITurnReport report = new TurnReport();

    private readonly TimeSpan answer = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly Queue<JsonElement> backlog = new();

    private readonly string[] details = ["item/agentMessage/delta", "item/reasoning/summaryTextDelta", "item/reasoning/textDelta", "item/reasoning/summaryPartAdded"];

    private string? thread = start.AiSessionId;

    private volatile string? turnId;

    private bool initialized;

    private bool opened;

    // What was said of servers while nothing ran that could report it.
    private readonly List<PromptEngineEvent> servers = [];

    private PromptContext? context;

    private string? counted;

    private readonly ConcurrentDictionary<int, TurnInput> steers = [];

    private int requests;

    private int retries;

    /// <inheritdoc />
    public bool IsRunning => host.IsRunning;

    /// <inheritdoc />
    public bool HasDied => host.HasDied;

    /// <inheritdoc />
    public string? Conversation => thread;

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Run(PromptInput prompt, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        turn.Begin();
        report.Begin();

        try
        {
            await Open(cancellation);

            foreach (string note in prompt.Notes)
            {
                await Request("thread/inject_items", new JsonObject
                {
                    ["threadId"] = thread,
                    ["items"] = new JsonArray(new JsonObject { ["type"] = "message", ["role"] = "developer", ["content"] = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = note }) })
                }, cancellation);
            }

            JsonObject parameters = new()
            {
                ["threadId"] = thread,
                ["input"] = Input(prompt),
                ["summary"] = "auto"
            };

            if (prompt.Model.Length > 0)
            {
                parameters["model"] = prompt.Model;
            }

            // Codex repeats the identifier with the message it records.
            if (prompt.Id is not null)
            {
                parameters["clientUserMessageId"] = prompt.Id;
            }

            if (prompt.Settings.TryGetValue("effort", out string? effort))
            {
                parameters["effort"] = effort;
            }

            if (prompt.Schema is not null)
            {
                parameters["outputSchema"] = JsonNode.Parse(prompt.Schema);
            }

            turn.Send(prompt.Id);
            JsonElement started = await Request("turn/start", parameters, cancellation);
            turnId = started.TryGetProperty("turn", out JsonElement begun) && begun.TryGetProperty("id", out JsonElement id) ? id.GetString() : null;

            if (turn.Start(prompt.Id))
            {
                await Interrupt(cancellation);
            }

            yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = thread! };

            foreach (PromptEngineEvent output in servers)
            {
                yield return output;
            }

            servers.Clear();
            retries = 0;

            while (turn.State != TurnState.Done)
            {
                if (await Next(cancellation) is not { } message)
                {
                    PromptFailure ended = await host.Ended(cancellation);
                    Stop();
                    turn.Complete();

                    foreach (PromptEngineEvent output in report.Failed(ended))
                    {
                        yield return output;
                    }

                    break;
                }

                if (!Notification(message, out string method, out JsonElement values))
                {
                    continue;
                }

                if (method == "thread/tokenUsage/updated")
                {
                    bool repeated = Repeated(values);

                    if (Matches(values, "turnId"))
                    {
                        report.Add(repeated ? new PromptUsage() : Spent(values));
                        context = Filled(values) ?? context;
                    }
                }
                else if (method == "turn/completed" && values.TryGetProperty("turn", out JsonElement finished) && finished.TryGetProperty("id", out JsonElement finishedId) && finishedId.GetString() == turnId)
                {
                    turn.Complete();

                    foreach (PromptEngineEvent output in HasFailed(finished) ? report.Failed(engine.Failure(finished)) : report.Finished())
                    {
                        yield return output;
                    }
                }
                else
                {
                    foreach (PromptEngineEvent output in engine.Read(method, values, turnId))
                    {
                        if (output.Kind == PromptEngineEventKind.Read)
                        {
                            turn.Record(output.Text);
                        }

                        yield return Counted(output);
                    }
                }
            }
        }
        finally
        {
            Finish();
        }
    }

    /// <inheritdoc />
    public async Task<bool> Steer(PromptInput input, CancellationToken cancellation = default)
    {
        if (await turn.Add(input.Id, input.Id, input.Work, input.IsDiscardable, cancellation) is not { } added)
        {
            return false;
        }

        // A note alone is only added to the conversation, which starts no turn when this one has ended.
        if (input.IsDiscardable)
        {
            turn.Drop(added);
            await Inject(input.Notes, cancellation);
            return true;
        }

        // An answer before the input was sent means that the turn is over, and that another may have begun.
        if (turnId is not { } active || added.Answer.IsCompleted)
        {
            turn.Drop(added);
            return false;
        }

        int id = Interlocked.Increment(ref requests);
        steers[id] = added;
        JsonObject parameters = new() { ["threadId"] = thread, ["expectedTurnId"] = active, ["input"] = Input(input) };

        if (input.Id is not null)
        {
            parameters["clientUserMessageId"] = input.Id;
        }

        try
        {
            await Write(new JsonObject { ["id"] = id, ["method"] = "turn/steer", ["params"] = parameters }.ToJsonString(), cancellation);

            // The answer is read by the run of the turn. Without one in time the input counts as accepted, and as lost unless the tool reports it as recorded.
            if (!await added.Answer.WaitAsync(answer, cancellation))
            {
                return false;
            }
        }
        catch (TimeoutException)
        {
        }
        finally
        {
            steers.TryRemove(id, out _);
        }

        await Inject(input.Notes, cancellation);
        return true;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Compact([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        turn.Begin();

        try
        {
            await Open(cancellation);

            turn.Send(takesInput: false);
            await Request("thread/compact/start", new JsonObject { ["threadId"] = thread }, cancellation);
            retries = 0;

            while (turn.State != TurnState.Done)
            {
                JsonElement message = await Next(cancellation) ?? throw await Ended();

                if (Notification(message, out string method, out JsonElement values) && method == "turn/started" && values.TryGetProperty("turn", out JsonElement begun) && begun.TryGetProperty("id", out JsonElement begunId))
                {
                    turnId = begunId.GetString();

                    if (turn.Start())
                    {
                        await Interrupt(cancellation);
                    }
                }
                else if (method == "turn/completed")
                {
                    turn.Complete();

                    if (values.TryGetProperty("turn", out JsonElement finished) && HasFailed(finished))
                    {
                        yield return PromptEngineEvent.Failed(engine.Failure(finished));
                    }
                    else
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = thread! };
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Finished };
                    }
                }
                else if (method == "thread/tokenUsage/updated")
                {
                    context = Filled(values) ?? context;
                }
                else
                {
                    foreach (PromptEngineEvent output in engine.Read(method, values, turnId).Where(output => output.Event is PromptRetryEvent or PromptModelChangedEvent or PromptServerEvent))
                    {
                        yield return Counted(output);
                    }
                }
            }
        }
        finally
        {
            Finish();
        }
    }

    /// <inheritdoc />
    public async Task<PromptContext> GetContext(CancellationToken cancellation = default)
    {
        await Open(cancellation);

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(engine.ContextWait);

        try
        {
            while (context is null)
            {
                JsonElement message = await Next(limit.Token) ?? throw await Ended();

                if (!Notification(message, out string method, out JsonElement values))
                {
                    continue;
                }

                if (method == "thread/tokenUsage/updated")
                {
                    context = Filled(values);
                }
                else
                {
                    servers.AddRange(engine.Read(method, values, null).Where(output => output.Event is PromptServerEvent));
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
        }

        return context ?? new PromptContext { Tokens = 0 };
    }

    /// <inheritdoc />
    public async Task<bool> Interrupt(CancellationToken cancellation = default)
    {
        TurnInterrupt interrupt = turn.Interrupt();

        if (interrupt != TurnInterrupt.Now || turnId is not { } running || thread is not { } id)
        {
            return interrupt == TurnInterrupt.Later;
        }

        await Write(new JsonObject { ["id"] = Interlocked.Increment(ref requests), ["method"] = "turn/interrupt", ["params"] = new JsonObject { ["threadId"] = id, ["turnId"] = running } }.ToJsonString(), cancellation);
        return true;
    }

    /// <inheritdoc />
    public void Stop()
        => host.Stop();

    /// <inheritdoc />
    public ValueTask DisposeAsync()
        => host.DisposeAsync();

    private async Task Inject(IReadOnlyList<string> notes, CancellationToken cancellation = default)
    {
        foreach (string note in notes)
        {
            await Write(new JsonObject
            {
                ["id"] = Interlocked.Increment(ref requests),
                ["method"] = "thread/inject_items",
                ["params"] = new JsonObject
                {
                    ["threadId"] = thread,
                    ["items"] = new JsonArray(new JsonObject { ["type"] = "message", ["role"] = "developer", ["content"] = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = note }) })
                }
            }.ToJsonString(), cancellation);
        }
    }

    // Codex may still be busy with a turn that was left before its end.
    private void Finish()
    {
        turn.End();
        turnId = null;

        if (!turn.IsReusable)
        {
            Stop();
        }
    }

    private bool HasFailed(JsonElement finished)
        => finished.TryGetProperty("status", out JsonElement state) && state.GetString() == "failed";

    private PromptEngineEvent Counted(PromptEngineEvent output)
    {
        if (output.Event is PromptRetryEvent retry)
        {
            return output with { Event = retry with { Attempt = ++retries } };
        }

        if (output.Kind is PromptEngineEventKind.Reply or PromptEngineEventKind.Working || output.Event is PromptDeltaEvent or PromptThinkingEvent or PromptToolCallEvent)
        {
            retries = 0;
        }

        return output;
    }

    private async Task Open(CancellationToken cancellation = default)
    {
        if (!initialized)
        {
            JsonObject capabilities = new() { ["experimentalApi"] = true };

            if (!start.IsDetailReported)
            {
                capabilities["optOutNotificationMethods"] = new JsonArray([.. details.Select(method => (JsonNode?)JsonValue.Create(method))]);
            }

            await Request("initialize", new JsonObject { ["clientInfo"] = new JsonObject { ["name"] = "Markwardt.LiveAi", ["version"] = "1" }, ["capabilities"] = capabilities }, cancellation);
            await Write(new JsonObject { ["method"] = "initialized" }.ToJsonString(), cancellation);
            initialized = true;
        }

        if (opened)
        {
            return;
        }

        JsonObject parameters = new()
        {
            ["cwd"] = start.WorkingFolder,
            ["approvalPolicy"] = "never",
            ["sandbox"] = "read-only",
            ["developerInstructions"] = start.Instructions
        };

        JsonObject config = [];

        if (start.Search)
        {
            config["web_search"] = "live";
        }

        if (start.Servers.Count > 0)
        {
            // Not on the command line, where every user of the computer could read what a server is given.
            config["mcp_servers"] = new JsonObject(start.Servers.Select(server => KeyValuePair.Create<string, JsonNode?>(server.Name, Describe(server))));
        }

        if (config.Count > 0)
        {
            parameters["config"] = config;
        }

        if (thread is null)
        {
            parameters["ephemeral"] = start.IsEphemeral;

            // Codex's paginated format keeps a history the library cannot read, and a fork of it needs its original.
            parameters["historyMode"] = "legacy";
        }
        else
        {
            parameters["threadId"] = thread;
        }

        JsonElement result = await Request(thread is null ? "thread/start" : "thread/resume", parameters, cancellation);
        thread = result.TryGetProperty("thread", out JsonElement found) && found.TryGetProperty("id", out JsonElement id) && id.GetString() is { Length: > 0 } text ? text : throw new PromptException("Codex did not report the thread of the conversation.");
        opened = true;
    }

    private JsonObject Describe(PromptEngineServer server)
    {
        JsonObject described = new() { ["default_tools_approval_mode"] = "approve" };

        if (server.Url is { } url)
        {
            described["url"] = url;

            if (server.BearerTokenVariable is { } variable)
            {
                described["bearer_token_env_var"] = variable;
            }

            if (server.Headers.Count > 0)
            {
                described["http_headers"] = new JsonObject(server.Headers.Select(header => KeyValuePair.Create<string, JsonNode?>(header.Key, JsonValue.Create(header.Value))));
            }
        }
        else
        {
            described["command"] = server.Command;
            described["args"] = new JsonArray([.. server.Arguments.Select(argument => (JsonNode?)JsonValue.Create(argument))]);

            if (server.EnvironmentVariables.Count > 0)
            {
                described["env"] = new JsonObject(server.EnvironmentVariables.Select(entry => KeyValuePair.Create<string, JsonNode?>(entry.Key, JsonValue.Create(entry.Value))));
            }
        }

        if (server.BearerToken is not null)
        {
            described["tool_timeout_sec"] = 3700;
        }

        return described;
    }

    private JsonArray Input(PromptInput prompt)
    {
        JsonArray input = new(new JsonObject { ["type"] = "text", ["text"] = prompt.Text, ["text_elements"] = new JsonArray() });

        foreach (string file in prompt.Files)
        {
            input.Add((JsonNode)new JsonObject { ["type"] = "localImage", ["path"] = file });
        }

        return input;
    }

    private PromptUsage Spent(JsonElement values)
        => values.TryGetProperty("tokenUsage", out JsonElement usage) && usage.TryGetProperty("last", out JsonElement last) && last.ValueKind == JsonValueKind.Object
            ? new PromptUsage { InputTokens = Count(last, "inputTokens") - Count(last, "cachedInputTokens"), CachedInputTokens = Count(last, "cachedInputTokens"), OutputTokens = Count(last, "outputTokens") }
            : new PromptUsage();

    private PromptContext? Filled(JsonElement values)
        => values.TryGetProperty("tokenUsage", out JsonElement usage) && usage.TryGetProperty("last", out JsonElement last) && last.ValueKind == JsonValueKind.Object
            ? new PromptContext { Tokens = Count(last, "totalTokens"), Limit = Count(usage, "modelContextWindow") is > 0 and long limit ? limit : null }
            : null;

    private long Count(JsonElement values, string name)
        => values.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long count) ? count : 0;

    private bool Matches(JsonElement values, string name)
        => values.TryGetProperty(name, out JsonElement value) && value.GetString() == turnId;

    private bool Notification(JsonElement message, out string method, out JsonElement values)
    {
        method = message.TryGetProperty("method", out JsonElement found) && found.ValueKind == JsonValueKind.String ? found.GetString() ?? string.Empty : string.Empty;
        values = message.TryGetProperty("params", out JsonElement parameters) && parameters.ValueKind == JsonValueKind.Object ? parameters : default;
        return method.Length > 0 && values.ValueKind == JsonValueKind.Object;
    }

    private void Answered(JsonElement message)
    {
        if (!message.TryGetProperty("id", out JsonElement id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out int number))
        {
            return;
        }

        if (steers.TryRemove(number, out TurnInput? added))
        {
            if (message.TryGetProperty("error", out _))
            {
                turn.Drop(added);
            }
            else
            {
                turn.Accept(added);
            }
        }
    }

    // The app server sends the latest counts again, such as with new limits, and they are only counted when the thread's total moved.
    private bool Repeated(JsonElement values)
    {
        if (!values.TryGetProperty("tokenUsage", out JsonElement usage) || !usage.TryGetProperty("total", out JsonElement total))
        {
            return false;
        }

        string now = total.GetRawText();
        bool same = now == counted;
        counted = now;
        return same;
    }

    private async Task<JsonElement?> Next(CancellationToken cancellation = default)
    {
        while (true)
        {
            JsonElement? message = backlog.Count > 0 ? backlog.Dequeue() : await Read(cancellation);

            if (message is not { } found)
            {
                return null;
            }

            if (found.TryGetProperty("method", out _))
            {
                if (found.TryGetProperty("id", out JsonElement id))
                {
                    await Write(new JsonObject { ["id"] = JsonNode.Parse(id.GetRawText()), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "The library does not answer requests of the tool." } }.ToJsonString(), cancellation);
                    continue;
                }

                return found;
            }

            Answered(found);
        }
    }

    private async Task<JsonElement?> Read(CancellationToken cancellation = default)
    {
        while (await process.StandardOutput.ReadLineAsync(cancellation) is { } line)
        {
            start.Trace?.Received(line);

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);

                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return document.RootElement.Clone();
                }
            }
            catch (JsonException)
            {
            }
        }

        return null;
    }

    private async Task<JsonElement> Request(string method, JsonObject parameters, CancellationToken cancellation = default)
    {
        int id = Interlocked.Increment(ref requests);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(answer);

        try
        {
            await Write(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters }.ToJsonString(), limit.Token);

            while (await Read(limit.Token) is { } message)
            {
                if (message.TryGetProperty("method", out _))
                {
                    if (message.TryGetProperty("id", out JsonElement asked))
                    {
                        await Write(new JsonObject { ["id"] = JsonNode.Parse(asked.GetRawText()), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "The library does not answer requests of the tool." } }.ToJsonString(), limit.Token);
                    }
                    else
                    {
                        backlog.Enqueue(message);
                    }

                    continue;
                }

                Answered(message);

                if (message.TryGetProperty("id", out JsonElement found) && found.ValueKind == JsonValueKind.Number && found.TryGetInt32(out int number) && number == id)
                {
                    if (message.TryGetProperty("error", out JsonElement error))
                    {
                        throw new PromptException(error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out JsonElement text) && text.GetString() is { Length: > 0 } reason ? reason : $"{engine.Identifier} refused a request.");
                    }

                    return message.TryGetProperty("result", out JsonElement result) ? result.Clone() : JsonDocument.Parse("{}").RootElement.Clone();
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new PromptException(host.Unanswered());
        }

        throw await Ended();
    }

    private async Task<PromptException> Ended()
        => new(await host.Ended());

    private async Task Write(string line, CancellationToken cancellation = default)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            start.Trace?.Sent(line);
            await process.StandardInput.WriteLineAsync(line.AsMemory(), cancellation);
            await process.StandardInput.FlushAsync(cancellation);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
        finally
        {
            writing.Release();
        }
    }
}
