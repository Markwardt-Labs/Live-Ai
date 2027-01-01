namespace Markwardt.LiveAi;

/// <summary>
/// A running <c>opencode serve --stdio</c>: the HTTP server of OpenCode 2.x that holds one conversation of the session, talked to with requests and read through its stream of server-sent events. The server lives as long as the standard input of the process is open.
/// </summary>
/// <param name="engine">The engine that started the process.</param>
/// <param name="process">The started process.</param>
/// <param name="start">What the process was started for.</param>
internal sealed class OpenCodeProcess(OpenCodeEngine engine, Process process, PromptEngineStart start) : IPromptProcess
{
    private readonly IProcessHost host = new ProcessHost(engine.Identifier, process);

    private readonly ITurnTracker turn = new TurnTracker();

    private readonly ITurnReport report = new TurnReport();

    private readonly PromptNotices notices = new();

    private readonly IPromptSchema schemas = new PromptSchema();

    private readonly TimeSpan answer = TimeSpan.FromSeconds(60);

    // How long the server is given to begin with input that came as it ended.
    private readonly TimeSpan beginning = TimeSpan.FromSeconds(5);

    private readonly CancellationTokenSource stopping = new();

    private readonly Channel<JsonElement> events = Channel.CreateUnbounded<JsonElement>(new UnboundedChannelOptions { SingleReader = true });

    private readonly TaskCompletionSource connected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly Dictionary<string, string> names = [];

    private readonly List<Choice> choices = [];

    private HttpClient? http;

    private string? session = start.AiSessionId;

    private string? provider;

    private string? model;

    private string? variant;

    private bool opened;

    private bool named;

    private PromptContext? context;

    private int exchanges;

    // Without its stream of events a server can do no more prompts, also while its process is not gone yet.
    /// <inheritdoc />
    public bool IsRunning => host.IsRunning && !events.Reader.Completion.IsCompleted;

    /// <inheritdoc />
    public bool HasDied => host.HasDied;

    /// <inheritdoc />
    public string? Conversation => session;

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Run(PromptInput prompt, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        turn.Begin();
        report.Begin();

        try
        {
            await Open(cancellation);
            await Configure(prompt, cancellation);

            // Told once, and before the prompt is sent, so that a new conversation is known whatever becomes of its first prompt. Any other event means that the server took the prompt.
            if (!named)
            {
                named = true;
                yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = session! };
            }

            foreach (PromptEngineEvent output in await Servers(cancellation))
            {
                yield return output;
            }

            Drain();
            turn.Send(prompt.Id);
            JsonElement posted = await Send(HttpMethod.Post, $"/api/session/{session}/prompt", Input(Said(prompt), prompt.Attachments, null), cancellation);

            if (turn.Start(Id(posted)))
            {
                await Interrupt(cancellation);
            }

            await foreach (PromptEngineEvent output in Consume(prompt.Schema is not null, false, cancellation))
            {
                yield return output;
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
        if (await turn.Add(input.Id, work: input.Work, isDiscardable: input.IsDiscardable, cancellation: cancellation) is not { } added)
        {
            return false;
        }

        try
        {
            JsonElement posted = await Send(HttpMethod.Post, $"/api/session/{session}/prompt", Input(Said(input), input.Attachments, "steer"), cancellation);
            turn.Accept(added, Id(posted));
            return true;
        }
        catch (PromptException)
        {
            return false;
        }
        finally
        {
            if (added.Name is null)
            {
                turn.Drop(added);
            }
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Compact([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        turn.Begin();
        report.Begin();

        try
        {
            await Open(cancellation);

            yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = session! };

            foreach (PromptEngineEvent output in await Servers(cancellation))
            {
                yield return output;
            }

            Drain();
            turn.Send(takesInput: false);
            await Send(HttpMethod.Post, $"/api/session/{session}/compact", new JsonObject(), cancellation);

            if (turn.Start())
            {
                await Interrupt(cancellation);
            }

            await foreach (PromptEngineEvent output in Consume(false, true, cancellation))
            {
                if (output.Kind is PromptEngineEventKind.Failed or PromptEngineEventKind.Finished || output.Event is PromptRetryEvent)
                {
                    yield return output;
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
        await Models(cancellation);

        if (context is { } known)
        {
            return known;
        }

        long declared = start.Settings.TryGetValue("context", out string? size) && long.TryParse(size, NumberStyles.Integer, CultureInfo.InvariantCulture, out long tokens) ? tokens : 0;
        PromptContext read = await engine.ReadContext(session!, Limit() ?? (declared > 0 ? declared : null), (path, token) => Send(HttpMethod.Get, path, null, token), cancellation);
        return context = read;
    }

    /// <inheritdoc />
    public async Task<bool> Interrupt(CancellationToken cancellation = default)
    {
        // The server does not stop a prompt it has not taken yet.
        TurnInterrupt interrupt = turn.Interrupt();

        if (interrupt != TurnInterrupt.Now)
        {
            return interrupt == TurnInterrupt.Later;
        }

        await Send(HttpMethod.Post, $"/api/session/{session}/interrupt", null, cancellation);
        return true;
    }

    /// <inheritdoc />
    public void Stop()
        => host.Stop();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            await stopping.CancelAsync();
        }
        finally
        {
            await host.DisposeAsync();
            http?.Dispose();
        }
    }

    // OpenCode may still be busy with work that was left before its end.
    private void Finish()
    {
        turn.End();

        if (!turn.IsReusable)
        {
            Stop();
        }
    }

    private async IAsyncEnumerable<PromptEngineEvent> Consume(bool structured, bool compacting, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        bool isLate = false;

        while (true)
        {
            if (isLate && !await Follows(cancellation))
            {
                await Release((await turn.Settle()).Held, cancellation);
                turn.Complete();

                foreach (PromptEngineEvent output in report.Finished())
                {
                    yield return output;
                }

                yield break;
            }

            if (await Next(cancellation) is not { } message)
            {
                PromptFailure ended = await host.Ended(cancellation);
                Stop();
                turn.Complete();

                foreach (PromptEngineEvent output in report.Failed(ended))
                {
                    yield return output;
                }

                yield break;
            }

            if (!message.TryGetProperty("type", out JsonElement kind) || !message.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("sessionID", out JsonElement owner) || owner.GetString() != session)
            {
                continue;
            }

            isLate &= kind.GetString() != "session.execution.started";

            switch (kind.GetString())
            {
                // OpenCode tries again by itself.
                case "session.retry.scheduled":
                    yield return PromptEngineEvent.Happened(Retry(message, data));
                    break;
                case "session.text.delta" when data.TryGetProperty("delta", out JsonElement delta) && delta.GetString() is { Length: > 0 } piece:
                    yield return PromptEngineEvent.Happened(new PromptDeltaEvent { Text = piece });
                    break;
                case "session.reasoning.delta" when data.TryGetProperty("delta", out JsonElement thought) && thought.GetString() is { Length: > 0 } reasoning:
                    yield return PromptEngineEvent.Happened(new PromptThinkingEvent { Text = reasoning });
                    break;
                case "session.compaction.started" when !compacting:
                    yield return PromptEngineEvent.Happened(new PromptNoticeEvent { Text = notices.Compacting });
                    break;
                case "session.synthetic" when data.TryGetProperty("text", out JsonElement note) && note.GetString() is { } reminder && reminder.Contains("output token limit", StringComparison.Ordinal):
                    yield return PromptEngineEvent.Happened(new PromptNoticeEvent { Text = notices.Continuing });
                    break;
                case "session.text.ended" when data.TryGetProperty("text", out JsonElement text) && text.GetString()?.Trim() is { Length: > 0 } reply:
                    yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = structured ? schemas.Bare(reply) : reply };
                    break;
                case "session.tool.input.started" when data.TryGetProperty("id", out JsonElement id) && data.TryGetProperty("name", out JsonElement name):
                    names[id.GetString() ?? string.Empty] = name.GetString() ?? string.Empty;
                    break;
                case "session.tool.called":
                    yield return PromptEngineEvent.Happened(Called(data));
                    break;
                case "session.tool.success":
                    yield return PromptEngineEvent.Happened(new PromptToolResultEvent { Id = Id(data), Output = Output(data), IsError = false });
                    break;
                case "session.tool.failed":
                    yield return PromptEngineEvent.Happened(new PromptToolResultEvent { Id = Id(data), Output = engine.ErrorText(data), IsError = true });
                    break;
                case "session.step.ended":
                    Counted(data);
                    break;
                case "session.inbox.delivered":
                    if (data.TryGetProperty("inboxID", out JsonElement inbox) && turn.Record(inbox.GetString() ?? string.Empty) is { } read)
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Read, Text = read };
                    }

                    break;
                case "session.compaction.ended":
                    Compacted(data);
                    break;
                case "session.compaction.failed":
                case "session.execution.failed":
                    foreach (PromptEngineEvent output in await Settle(cancellation))
                    {
                        yield return output;
                    }

                    // The execution of a failed compaction goes on to report its own end, which the next prompt must not take for its.
                    if (kind.GetString() == "session.compaction.failed")
                    {
                        Stop();
                    }

                    turn.Complete();

                    foreach (PromptEngineEvent output in report.Failed(engine.Failure(data)))
                    {
                        yield return output;
                    }

                    yield break;
                case "session.execution.succeeded":
                    (IReadOnlyList<string> recorded, IReadOnlyList<string> held) = await turn.Settle();

                    foreach (string id in recorded)
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Read, Text = id };
                    }

                    // Input that came as the execution ended starts another, which belongs to this work.
                    if (held.Count > 0 && turn.Waiting.Any(input => !input.IsDiscardable))
                    {
                        isLate = true;
                        break;
                    }

                    await Release(held, cancellation);

                    turn.Complete();

                    foreach (PromptEngineEvent output in report.Finished())
                    {
                        yield return output;
                    }

                    yield break;
                case "session.execution.interrupted":
                    foreach (PromptEngineEvent output in await Settle(cancellation))
                    {
                        yield return output;
                    }

                    turn.Complete();

                    foreach (PromptEngineEvent output in report.Finished())
                    {
                        yield return output;
                    }

                    yield break;
            }
        }
    }

    private PromptRetryEvent Retry(JsonElement message, JsonElement data)
    {
        // The attempt that is scheduled is counted, so the first retry is the second attempt.
        int attempt = data.TryGetProperty("attempt", out JsonElement number) && number.TryGetInt32(out int count) ? Math.Max(1, count - 1) : 1;
        TimeSpan? delay = data.TryGetProperty("at", out JsonElement at) && at.TryGetInt64(out long due) && message.TryGetProperty("created", out JsonElement created) && created.TryGetInt64(out long made) && due >= made ? TimeSpan.FromMilliseconds(due - made) : null;
        return new PromptRetryEvent { Attempt = attempt, Delay = delay, Failure = engine.Failure(data) };
    }

    // OpenCode keeps input the AI did not get to for the next prompt. It is taken out of its inbox, since the library gives it again itself.
    private async Task<IReadOnlyList<PromptEngineEvent>> Settle(CancellationToken cancellation = default)
    {
        (IReadOnlyList<string> recorded, IReadOnlyList<string> held) = await turn.Settle();
        await Release(held, cancellation);
        return [.. recorded.Select(id => new PromptEngineEvent { Kind = PromptEngineEventKind.Read, Text = id })];
    }

    private async Task Release(IReadOnlyList<string> held, CancellationToken cancellation = default)
    {
        foreach (string inbox in held)
        {
            await Withdraw(inbox, cancellation);
        }

        // Input that reached an execution which had ended starts another, which nothing would read.
        if (held.Count > 0)
        {
            await Abandon(cancellation);
        }
    }

    // Whether the server says anything more, if only that it is gone.
    private async Task<bool> Follows(CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(beginning);

        try
        {
            await events.Reader.WaitToReadAsync(limit.Token);
            return true;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task Withdraw(string inbox, CancellationToken cancellation = default)
    {
        try
        {
            await Send(HttpMethod.Delete, $"/api/session/{session}/inbox/{inbox}", null, cancellation);
        }
        catch (PromptException)
        {
        }
    }

    // What an earlier process left in the inbox, when it died, was given again by the library or was dropped with its session.
    private async Task Clear(CancellationToken cancellation = default)
    {
        JsonElement listed;

        try
        {
            listed = await Send(HttpMethod.Get, $"/api/session/{session}/inbox", null, cancellation);
        }
        catch (PromptException)
        {
            return;
        }

        foreach (JsonElement item in listed.ValueKind == JsonValueKind.Array ? [.. listed.EnumerateArray()] : Array.Empty<JsonElement>())
        {
            if (item.TryGetProperty("type", out JsonElement type) && type.GetString() == "user" && Id(item) is { Length: > 0 } inbox)
            {
                await Withdraw(inbox, cancellation);
            }
        }
    }

    private PromptToolCallEvent Called(JsonElement data)
    {
        string id = Id(data);
        string title = names.GetValueOrDefault(id, string.Empty);
        (string? server, string tool) = Split(title);
        return new PromptToolCallEvent { Id = id, Server = server, Name = tool, Input = (data.TryGetProperty("input", out JsonElement input) ? input : default).AsInput() };
    }

    private string Id(JsonElement data)
        => data.TryGetProperty("id", out JsonElement id) ? id.GetString() ?? string.Empty : string.Empty;

    private string Output(JsonElement data)
        => data.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array ? string.Join("\n", content.EnumerateArray().Where(part => part.TryGetProperty("text", out _)).Select(part => part.GetProperty("text").GetString())) : string.Empty;

    private (string? Server, string Name) Split(string title)
    {
        foreach (PromptEngineServer server in start.Servers)
        {
            string prefix = $"{engine.ToolPrefix(server.Name)}_";

            if (title.StartsWith(prefix, StringComparison.Ordinal) && title.Length > prefix.Length)
            {
                return (server.Name, title[prefix.Length..]);
            }
        }

        return (null, title);
    }

    private void Counted(JsonElement data)
    {
        if (!data.TryGetProperty("tokens", out JsonElement tokens) || tokens.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        long cached = tokens.TryGetProperty("cache", out JsonElement cache) ? engine.Count(cache, "read") : 0;
        long input = engine.Count(tokens, "input");
        long output = engine.Count(tokens, "output") + engine.Count(tokens, "reasoning");
        report.Add(new PromptUsage { InputTokens = input, CachedInputTokens = cached, OutputTokens = output });
        context = new PromptContext { Tokens = input + cached + output, Limit = Limit() };
    }

    // The conversation is what the summary says now, until the next prompt tells what it takes with the instructions and tools.
    private void Compacted(JsonElement data)
    {
        if (!data.TryGetProperty("tokens", out JsonElement tokens) || tokens.ValueKind != JsonValueKind.Object)
        {
            context = null;
            return;
        }

        long output = engine.Count(tokens, "output") + engine.Count(tokens, "reasoning");
        report.Add(new PromptUsage { InputTokens = engine.Count(tokens, "input"), CachedInputTokens = tokens.TryGetProperty("cache", out JsonElement cache) ? engine.Count(cache, "read") : 0, OutputTokens = output });
        context = new PromptContext { Tokens = engine.Count(tokens, "output"), Limit = Limit() };
    }

    private long? Limit()
        => choices.FirstOrDefault(choice => choice.Provider == provider && choice.Model == model)?.Context is > 0 and long limit ? limit : null;

    private string Said(PromptInput prompt)
    {
        string said = engine.Plain(prompt);
        return prompt.Schema is { } schema ? $"{said}\n\nAnswer with a single JSON object that follows this JSON Schema and nothing else: no code fence and no commentary.\n{schema}" : said;
    }

    private JsonObject Input(string said, IReadOnlyList<PromptAttachment> attachments, string? delivery)
    {
        JsonObject body = new() { ["text"] = said };

        if (delivery is not null)
        {
            body["delivery"] = delivery;
        }

        if (attachments.Count > 0)
        {
            body["files"] = new JsonArray([.. attachments.Select(attachment => (JsonNode)new JsonObject { ["uri"] = $"data:{attachment.MediaType};base64,{Convert.ToBase64String(attachment.Content.Span)}", ["name"] = attachment.Name })]);
        }

        return body;
    }

    private async Task Abandon(CancellationToken cancellation = default)
    {
        try
        {
            await Send(HttpMethod.Post, $"/api/session/{session}/interrupt", null, cancellation);
        }
        catch (PromptException)
        {
        }
    }

    private void Drain()
    {
        while (events.Reader.TryRead(out _))
        {
        }
    }

    private async Task Open(CancellationToken cancellation = default)
    {
        if (opened)
        {
            return;
        }

        try
        {
            await Connect(cancellation);
        }
        finally
        {
            // The address of the server is reported once, so a start that failed halfway cannot be tried again.
            if (!opened)
            {
                Stop();
            }
        }
    }

    private async Task Connect(CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(answer);
        string url;

        try
        {
            string line = await process.StandardOutput.ReadLineAsync(limit.Token) ?? throw await Ended();
            using JsonDocument document = JsonDocument.Parse(line);
            url = document.RootElement.GetProperty("url").GetString() ?? throw await Ended();
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw await Ended();
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            Stop();
            throw new PromptException($"{engine.Identifier} did not start its server in time.");
        }

        string password = process.StartInfo.Environment.TryGetValue("OPENCODE_SERVER_PASSWORD", out string? given) ? given ?? string.Empty : string.Empty;
        http = new HttpClient { BaseAddress = new Uri(url), Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"opencode:{password}")));
        http.DefaultRequestHeaders.Add("x-opencode-directory", start.WorkingFolder);

        _ = Task.Run(() => Pump(stopping.Token), CancellationToken.None);
        await connected.Task.WaitAsync(answer, cancellation);
        await Ready(cancellation);

        if (session is null)
        {
            JsonElement created = await Send(HttpMethod.Post, "/api/session", new JsonObject(), cancellation);
            session = created.TryGetProperty("id", out JsonElement id) && id.GetString() is { Length: > 0 } text ? text : throw new PromptException($"{engine.Identifier} did not report the session.");
        }
        else
        {
            _ = await Send(HttpMethod.Get, $"/api/session/{session}", null, cancellation);
            await Clear(cancellation);
        }

        opened = true;
    }

    private async Task Ready(CancellationToken cancellation = default)
    {
        string[] wanted = [.. start.Servers.Select(server => server.Name)];
        string[] required = [.. start.Servers.Where(server => server.Tools is not null).Select(server => server.Name)];
        DateTime until = DateTime.UtcNow + engine.ConnectWait;
        int attempts = 0;

        while (true)
        {
            JsonElement list = await Send(HttpMethod.Get, "/api/mcp", null, cancellation);
            IReadOnlyList<(string Name, string Status)> servers = [.. list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(server => (server.TryGetProperty("name", out JsonElement name) ? name.GetString() ?? string.Empty : string.Empty, server.TryGetProperty("status", out JsonElement status) && status.TryGetProperty("status", out JsonElement value) ? value.GetString() ?? string.Empty : string.Empty)) : []];
            bool settled = wanted.All(name => servers.Any(server => server.Name == name && server.Status is not ("connecting" or "pending" or "")));
            string[] broken = [.. servers.Where(server => wanted.Contains(server.Name) && server.Status is "failed" or "needs_auth").Select(server => server.Name)];

            if (broken.Length > 0 && attempts < 2 && DateTime.UtcNow < until)
            {
                attempts++;

                foreach (string name in broken)
                {
                    try
                    {
                        _ = await Send(HttpMethod.Post, $"/api/experimental/mcp/{Uri.EscapeDataString(name)}/connect", null, cancellation);
                    }
                    catch (PromptException)
                    {
                    }
                }

                await Task.Delay(engine.PollInterval, cancellation);
                continue;
            }

            if (required.FirstOrDefault(name => broken.Contains(name)) is { } lost)
            {
                throw new PromptException($"{engine.Identifier} could not connect to the tools of the library (the MCP server '{lost}'), so it would have none.");
            }

            if (settled)
            {
                if (wanted.Length > 0)
                {
                    await Task.Delay(engine.RegisterWait, cancellation);
                }

                return;
            }

            if (DateTime.UtcNow >= until)
            {
                if (required.All(name => servers.Any(server => server.Name == name && server.Status == "connected")))
                {
                    return;
                }

                throw new PromptException($"{engine.Identifier} did not connect to its tools in time.");
            }

            await Task.Delay(engine.PollInterval, cancellation);
        }
    }

    private async Task<IReadOnlyList<PromptEngineEvent>> Servers(CancellationToken cancellation = default)
    {
        if (start.Servers.All(server => server.Tools is not null))
        {
            return [];
        }

        JsonElement list = await Send(HttpMethod.Get, "/api/mcp", null, cancellation);
        return list.ValueKind == JsonValueKind.Array ? [.. list.EnumerateArray().Where(server => server.TryGetProperty("status", out _)).SelectMany(server => PromptEngineEvent.Server(Text(server, "name"), Text(server.GetProperty("status"), "status"), Text(server.GetProperty("status"), "error")))] : [];
    }

    private string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task Configure(PromptInput prompt, CancellationToken cancellation = default)
    {
        await Models(cancellation);

        int slash = prompt.Model.IndexOf('/');

        if (slash <= 0)
        {
            return;
        }

        (string providerId, string modelId) = (prompt.Model[..slash], prompt.Model[(slash + 1)..]);
        string? wantedVariant = prompt.Settings.GetValueOrDefault("variant");

        if (providerId == provider && modelId == model && wantedVariant == variant)
        {
            return;
        }

        JsonObject choice = new() { ["id"] = modelId, ["providerID"] = providerId };

        if (wantedVariant is not null)
        {
            choice["variant"] = wantedVariant;
        }

        _ = await Send(HttpMethod.Post, $"/api/session/{session}/model", new JsonObject { ["model"] = choice }, cancellation);
        (provider, model, variant) = (providerId, modelId, wantedVariant);
    }

    private async Task Models(CancellationToken cancellation = default)
    {
        if (choices.Count > 0)
        {
            return;
        }

        JsonElement list = await Send(HttpMethod.Get, "/api/model", null, cancellation);

        if (list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement entry in list.EnumerateArray())
            {
                string providerId = entry.TryGetProperty("providerID", out JsonElement owner) ? owner.GetString() ?? string.Empty : string.Empty;
                string modelId = entry.TryGetProperty("modelID", out JsonElement id) ? id.GetString() ?? string.Empty : string.Empty;
                long window = entry.TryGetProperty("limit", out JsonElement limit) ? engine.Count(limit, "context") : 0;
                choices.Add(new Choice(providerId, modelId, window));
            }
        }

        if (provider is null && (await TryDefault(cancellation)) is { } fallback)
        {
            (provider, model) = fallback;
        }
    }

    private async Task<(string Provider, string Model)?> TryDefault(CancellationToken cancellation = default)
    {
        try
        {
            JsonElement value = await Send(HttpMethod.Get, "/api/model/default", null, cancellation);
            string? providerId = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("providerID", out JsonElement owner) ? owner.GetString() : null;
            string? modelId = value.ValueKind == JsonValueKind.Object && (value.TryGetProperty("modelID", out JsonElement id) || value.TryGetProperty("id", out id)) ? id.GetString() : null;
            return providerId is not null && modelId is not null ? (providerId, modelId) : null;
        }
        catch (PromptException)
        {
            return null;
        }
    }

    private async Task<JsonElement> Send(HttpMethod method, string path, JsonObject? body, CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(answer);
        using HttpRequestMessage request = new(method, path) { Content = body is null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

        try
        {
            int exchange = Interlocked.Increment(ref exchanges);
            start.Trace?.Sent(new JsonObject { ["id"] = exchange, ["method"] = method.Method, ["path"] = path, ["body"] = body?.DeepClone() }.ToJsonString());
            using HttpResponseMessage response = await http!.SendAsync(request, limit.Token);
            string text = await response.Content.ReadAsStringAsync(limit.Token);
            start.Trace?.Received(new JsonObject { ["id"] = exchange, ["status"] = (int)response.StatusCode, ["body"] = text }.ToJsonString());

            if (!response.IsSuccessStatusCode)
            {
                throw new PromptException(Reason(text, response));
            }

            if (text.Length == 0)
            {
                return JsonDocument.Parse("{}").RootElement.Clone();
            }

            using JsonDocument document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("data", out JsonElement data) ? data.Clone() : document.RootElement.Clone();
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new PromptException(host.Unanswered());
        }
        catch (HttpRequestException)
        {
            throw await Ended();
        }
    }

    private string Reason(string text, HttpResponseMessage response)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            return engine.ErrorText(document.RootElement);
        }
        catch (JsonException)
        {
            return text.Length > 0 ? text : $"{engine.Identifier} answered {(int)response.StatusCode}.";
        }
    }

    private async Task Pump(CancellationToken cancellation)
    {
        try
        {
            using HttpRequestMessage request = new(HttpMethod.Get, "/api/event");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            using HttpResponseMessage response = await http!.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
            response.EnsureSuccessStatusCode();
            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellation);
            using StreamReader reader = new(stream, Encoding.UTF8);

            while (await reader.ReadLineAsync(cancellation) is { } line)
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    using JsonDocument document = JsonDocument.Parse(line[5..]);

                    if (document.RootElement.TryGetProperty("type", out JsonElement kind) && kind.GetString() == "server.connected")
                    {
                        connected.TrySetResult();
                    }

                    start.Trace?.Received($"{{\"event\":{line[5..]}}}");
                    events.Writer.TryWrite(document.RootElement.Clone());
                }
                catch (JsonException)
                {
                }
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            events.Writer.TryComplete();
            connected.TrySetResult();
        }
    }

    private async Task<JsonElement?> Next(CancellationToken cancellation = default)
    {
        try
        {
            return await events.Reader.ReadAsync(cancellation);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    private async Task<PromptException> Ended()
        => new(await host.Ended());

    private sealed record Choice(string Provider, string Model, long Context);
}
