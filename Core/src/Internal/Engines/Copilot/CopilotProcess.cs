namespace Markwardt.LiveAi;

/// <summary>
/// A running <c>copilot --headless --stdio</c>, which can also be asked a single thing.
/// </summary>
internal interface ICopilotProcess : IPromptProcess
{
    /// <summary>
    /// Sends one request that needs no conversation.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <param name="parameters">The parameters.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The result.</returns>
    /// <exception cref="PromptSessionException">The request was refused, or the process stopped.</exception>
    Task<JsonElement> Call(string method, JsonObject parameters, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="engine">Describes the session and reads what it reports.</param>
/// <param name="process">The started process, whose streams are redirected.</param>
/// <param name="start">What the process was started for.</param>
internal sealed class CopilotProcess(CopilotEngine engine, Process process, PromptEngineStart start) : ICopilotProcess
{
    private readonly Task<string> errors = process.StandardError.ReadToEndAsync(CancellationToken.None);

    private readonly ICopilotConnection connection = new CopilotConnection(process.StandardInput.BaseStream, process.StandardOutput.BaseStream, start.Trace);

    private readonly TimeSpan grace = TimeSpan.FromSeconds(5);

    private readonly TimeSpan answer = TimeSpan.FromSeconds(60);

    // How long a turn that reported an error is given to recover or end by itself.
    private readonly TimeSpan recovery = TimeSpan.FromSeconds(5);

    private readonly object gate = new();

    // The inputs that were sent and not yet recorded by the tool: its identifier of the message, and the library's.
    private readonly Dictionary<string, string?> sent = [];

    private string? session = start.AiSessionId;

    private string? model;

    private string? effort;

    private bool connected;

    private bool opened;

    private bool running;

    private bool sending;

    private bool abortWhenSent;

    private bool compacting;

    private int steering;

    private string? windows;

    private PromptContext? context;

    private int disposed;

    /// <inheritdoc />
    public bool IsRunning
    {
        get
        {
            try
            {
                return !process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <inheritdoc />
    public async Task<JsonElement> Call(string method, JsonObject parameters, CancellationToken cancellation = default)
    {
        await Connect(cancellation);
        return await Request(method, parameters, cancellation: cancellation);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Run(PromptInput prompt, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        bool completed = false;

        try
        {
            await Open(prompt, cancellation);

            lock (gate)
            {
                (sending, abortWhenSent) = (true, false);
                sent.Clear();
            }

            connection.Drain();
            // Copilot tells the model nothing of an interrupt, and the model would then finish what was stopped before anything else.
            PromptInput given = await engine.WasInterrupted(session!, cancellation) ? prompt with { Notes = [.. prompt.Notes, engine.Interrupted] } : prompt;
            JsonObject parameters = Message(given, "enqueue");

            if (prompt.Schema is not null && engine.FollowsSchemas(prompt.Model))
            {
                parameters["responseFormat"] = new JsonObject { ["type"] = "json_schema", ["jsonSchema"] = new JsonObject { ["name"] = "response", ["strict"] = true, ["schema"] = JsonNode.Parse(prompt.Schema) } };
            }
            else if (prompt.Schema is not null)
            {
                parameters["displayPrompt"] = prompt.Text;
                parameters["prompt"] = $"{parameters["prompt"]}\n\nAnswer with a single JSON object that follows this JSON Schema and nothing else: no code fence and no commentary.\n{prompt.Schema}";
            }

            await Request("session.send", parameters, result => Sent(result, prompt.Id), cancellation);

            lock (gate)
            {
                sending = false;
                running = true;
            }

            bool abort;

            lock (gate)
            {
                abort = abortWhenSent;
            }

            if (abort)
            {
                await Interrupt(cancellation);
            }

            yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = session! };

            await foreach (PromptEngineEvent output in Consume(cancellation))
            {
                yield return output;
            }

            completed = true;
        }
        finally
        {
            lock (gate)
            {
                running = false;
                sending = false;
            }

            if (!completed)
            {
                Stop();
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> Steer(PromptInput input, CancellationToken cancellation = default)
    {
        lock (gate)
        {
            if (!running)
            {
                return false;
            }

            steering++;
        }

        try
        {
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(answer);
            await connection.Request("session.send", Message(input, "immediate"), result => Sent(result, input.Id), limit.Token);
            return true;
        }
        catch (PromptSessionException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            // Without an answer in time the input counts as accepted, and as lost unless the tool reports it as recorded.
            return true;
        }
        finally
        {
            lock (gate)
            {
                steering--;
            }
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Compact([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        bool completed = false;

        try
        {
            await Open(null, cancellation);
            connection.Drain();

            lock (gate)
            {
                compacting = true;
            }

            // The answer comes when the summary has been written, which a large conversation takes a while for.
            Task<JsonElement> request = connection.Request("session.history.compact", new JsonObject { ["sessionId"] = session }, cancellation: cancellation);
            PromptFailure? failure = null;
            PromptUsage used = new();

            while (true)
            {
                using CancellationTokenSource reading = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                Task<JsonElement?> next = connection.Next(reading.Token);

                if (await Task.WhenAny(next, request) == request)
                {
                    await reading.CancelAsync();
                    break;
                }

                if (await next is not { } message)
                {
                    break;
                }

                if (!Event(message, out string type, out JsonElement data))
                {
                    continue;
                }

                if (type == "model.call_failure")
                {
                    failure = Failure(data);
                }
                else if (type == "assistant.turn_retry")
                {
                    yield return Retry(failure);
                }
                else if (type == "session.compaction_complete" && data.TryGetProperty("compactionTokensUsed", out JsonElement tokens) && tokens.ValueKind == JsonValueKind.Object)
                {
                    used = used.Plus(Usage(tokens));
                }
            }

            JsonElement result = default;
            PromptFailure? refused = null;

            try
            {
                result = await request;
            }
            catch (PromptSessionException exception)
            {
                refused = failure ?? exception.Failure;
            }

            completed = true;

            if (used != new PromptUsage())
            {
                yield return Happened(new PromptUsageEvent { Usage = used });
            }

            if (refused is null && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("success", out JsonElement success) && success.ValueKind == JsonValueKind.False)
            {
                refused = failure ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = "Copilot could not compact the conversation." };
            }

            if (refused is not null)
            {
                yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Failed, Text = refused.Message, Failure = refused };
            }
            else
            {
                yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = session! };
                yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Finished };
            }
        }
        finally
        {
            lock (gate)
            {
                compacting = false;
            }

            if (!completed)
            {
                Stop();
            }
        }
    }

    /// <inheritdoc />
    public async Task<PromptContext> GetContext(CancellationToken cancellation = default)
    {
        await Open(null, cancellation);
        PromptModel? known = model is null ? null : engine.Listed(model);
        long limit = known?.ContextLimit ?? context?.Limit ?? 128_000;
        JsonElement result = await Request("session.metadata.contextInfo", new JsonObject { ["sessionId"] = session, ["promptTokenLimit"] = limit, ["outputTokenLimit"] = 0 }, cancellation: cancellation);

        // There is none before the first prompt of a conversation.
        return result.TryGetProperty("contextInfo", out JsonElement info) && info.ValueKind == JsonValueKind.Object
            ? new PromptContext { Tokens = Count(info, "totalTokens"), Limit = Count(info, "promptTokenLimit") }
            : context ?? new PromptContext { Tokens = 0, Limit = 0 };
    }

    /// <inheritdoc />
    public async Task<bool> Interrupt(CancellationToken cancellation = default)
    {
        bool compaction;

        lock (gate)
        {
            if (sending)
            {
                abortWhenSent = true;
                return true;
            }

            compaction = compacting;

            if (!running && !compaction)
            {
                return false;
            }
        }

        // The answer is not waited for: the turn ending is what counts.
        string method = compaction ? "session.history.abortManualCompaction" : "session.abort";
        JsonObject parameters = new() { ["sessionId"] = session };

        if (!compaction)
        {
            parameters["reason"] = "user_initiated";
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(recovery);

        try
        {
            await connection.Request(method, parameters, cancellation: limit.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
        }

        return true;
    }

    /// <inheritdoc />
    public void Stop()
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 1)
        {
            return;
        }

        try
        {
            process.StandardInput.Close();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
        }

        using CancellationTokenSource timeout = new(grace);

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            Stop();
        }

        process.Dispose();

        if (start.IsEphemeral && session is not null)
        {
            engine.Discard(session);
        }
    }

    private async IAsyncEnumerable<PromptEngineEvent> Consume([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        PromptUsage used = new();
        PromptFailure? failure = null;
        PromptFailure? error = null;
        int attempts = 0;
        bool aborted = false;

        while (true)
        {
            JsonElement? message;
            bool waited = false;

            using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                // A turn that does not end after an error, or an input that never gets recorded, is not waited for.
                if (error is not null)
                {
                    limit.CancelAfter(recovery);
                }

                try
                {
                    message = await connection.Next(limit.Token);
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    message = null;
                    waited = true;
                }
            }

            if (message is null)
            {
                if (Spent(used) is { } before)
                {
                    yield return before;
                }

                if (!waited)
                {
                    Stop();
                }

                PromptFailure cause = error ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = await Ended() };
                yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Failed, Text = cause.Message, Failure = cause };

                if (waited)
                {
                    Stop();
                }

                yield break;
            }

            // Subagents are switched off; what one would report is not the answer.
            if (!Event(message.Value, out string type, out JsonElement data) || message.Value.GetProperty("params").GetProperty("event").TryGetProperty("agentId", out _))
            {
                continue;
            }

            switch (type)
            {
                case "permission.requested":
                    await Permit(data, cancellation);
                    break;
                case "user.message":
                    if (Recorded(data) is { } read)
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Read, Text = read };
                    }

                    break;
                case "assistant.message_delta" when Text(data, "deltaContent") is { } delta:
                    yield return Happened(new PromptDeltaEvent { Text = delta });
                    break;
                case "assistant.reasoning_delta" when Text(data, "deltaContent") is { } thought:
                    yield return Happened(new PromptThinkingEvent { Text = thought });
                    break;
                case "assistant.message":
                    (error, attempts) = (null, 0);

                    if (Text(data, "content") is { } reply && !string.IsNullOrWhiteSpace(reply))
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = reply };
                    }

                    break;
                case "tool.execution_start":
                    yield return Happened(engine.ToolCall(data));
                    break;
                case "tool.execution_complete":
                    yield return Happened(engine.ToolResult(data));
                    break;
                case "assistant.usage":
                    used = used.Plus(Usage(data));

                    if (Quotas(data) is { } changed)
                    {
                        yield return Happened(new PromptWindowsEvent { Windows = changed });
                    }

                    break;
                case "session.usage_info":
                    context = new PromptContext { Tokens = Count(data, "currentTokens"), Limit = Count(data, "tokenLimit") };
                    break;
                case "session.compaction_start":
                    yield return Happened(new PromptNoticeEvent { Text = engine.Compacting });
                    break;
                case "session.compaction_complete" when data.TryGetProperty("compactionTokensUsed", out JsonElement tokens) && tokens.ValueKind == JsonValueKind.Object:
                    used = used.Plus(Usage(tokens));
                    break;
                case "model.call_failure":
                    failure = Failure(data);
                    attempts++;
                    break;
                case "assistant.turn_retry":
                    yield return Retry(failure, Math.Max(attempts, 1));
                    break;
                case "session.model_change" when Text(data, "cause") is { } cause && Text(data, "newModel") is { } other:
                    // The next prompt sets the chosen model again.
                    model = other;
                    yield return Happened(new PromptModelChangedEvent { From = Text(data, "previousModel"), To = other, Reason = cause });
                    break;
                case "session.error":
                    error = Failure(data, failure);

                    // Input that waits would be run by the tool although the library takes the work for failed.
                    if (Steered)
                    {
                        _ = connection.Request("session.queue.clear", new JsonObject { ["sessionId"] = session }, cancellation: CancellationToken.None).ContinueWith(static task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    }

                    break;
                case "abort":
                    aborted = true;
                    break;
                case "session.idle":
                    aborted |= data.TryGetProperty("aborted", out JsonElement stopped) && stopped.ValueKind == JsonValueKind.True;

                    // Input given as the turn ended starts another one, which belongs to this work.
                    if (!aborted && error is null && Steered)
                    {
                        break;
                    }

                    if (error is not null && !aborted)
                    {
                        if (Spent(used) is { } before)
                        {
                            yield return before;
                        }

                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Failed, Text = error.Message, Failure = error };
                    }
                    else
                    {
                        yield return Happened(new PromptUsageEvent { Usage = used });
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Finished };
                    }

                    yield break;
            }
        }
    }

    private bool Steered
    {
        get
        {
            lock (gate)
            {
                return steering > 0 || sent.Count > 0;
            }
        }
    }

    private void Sent(JsonElement result, string? id)
    {
        if (Text(result, "messageId") is { } message)
        {
            lock (gate)
            {
                sent[message] = id;
            }
        }
    }

    private string? Recorded(JsonElement data)
    {
        if (Text(data, "messageId") is not { } message)
        {
            return null;
        }

        lock (gate)
        {
            return sent.Remove(message, out string? id) ? id : null;
        }
    }

    private JsonObject Message(PromptInput input, string mode)
    {
        JsonObject parameters = new() { ["sessionId"] = session, ["mode"] = mode, ["prompt"] = input.Text };

        // The notes are for the AI alone, so what the user said is what the conversation shows.
        if (input.Notes.Count > 0)
        {
            parameters["displayPrompt"] = input.Text;
            parameters["prompt"] = ((IPromptEngine)engine).Plain(input);
        }

        if (input.Attachments.Count > 0)
        {
            parameters["attachments"] = new JsonArray([.. input.Attachments.Select(attachment => (JsonNode?)new JsonObject { ["type"] = "blob", ["data"] = Convert.ToBase64String(attachment.Content.Span), ["mimeType"] = attachment.MediaType, ["displayName"] = attachment.Name })]);
        }

        return parameters;
    }

    // Only the tools of the session's servers are offered to the model, and a request for anything else is refused.
    private async Task Permit(JsonElement data, CancellationToken cancellation = default)
    {
        if (Text(data, "requestId") is not { } request)
        {
            return;
        }

        JsonElement asked = data.TryGetProperty("permissionRequest", out JsonElement found) ? found : default;
        bool allowed = Text(asked, "kind") == "mcp" && Text(asked, "serverName") is { } server && start.Servers.Any(entry => entry.Name == server);

        await Request("session.permissions.handlePendingPermissionRequest", new JsonObject
        {
            ["sessionId"] = session,
            ["requestId"] = request,
            ["result"] = new JsonObject { ["kind"] = allowed ? "approve-once" : "reject" }
        }, cancellation: cancellation);
    }

    private async Task Connect(CancellationToken cancellation = default)
    {
        if (connected)
        {
            return;
        }

        await Request("connect", new JsonObject { ["supportedTaskKinds"] = new JsonArray("agent", "client", "shell") }, cancellation: cancellation);
        connected = true;
    }

    private async Task Open(PromptInput? prompt, CancellationToken cancellation = default)
    {
        await Connect(cancellation);
        string? wanted = prompt is { Model.Length: > 0 } ? prompt.Model : start.Model;
        string? level = (prompt?.Settings ?? start.Settings).GetValueOrDefault("effort");

        if (!opened)
        {
            JsonObject parameters = engine.SessionParameters(start);

            if (wanted is not null)
            {
                parameters["model"] = engine.Qualified(wanted);
            }

            if (level is not null)
            {
                parameters["reasoningEffort"] = level;
            }

            string id = session ?? engine.NewSessionId();
            parameters["sessionId"] = id;

            try
            {
                await Request(session is null ? "session.create" : "session.resume", parameters, cancellation: cancellation);
            }
            catch (PromptSessionException exception) when (IsRunning)
            {
                throw await SignedOut(cancellation) ? new PromptSessionException(new PromptFailure { Kind = PromptFailureKind.Authentication, Message = exception.Message, IsRetryable = false }) : exception;
            }

            session = id;
            (model, effort) = (wanted, level);

            await Request("session.options.update", new JsonObject
            {
                ["sessionId"] = session,
                ["skipCustomInstructions"] = (start.IsUntrusted || start.IsSandboxed) && engine.LeadsOut(start.WorkingFolder),
                ["customAgentsLocalOnly"] = true,
                ["coauthorEnabled"] = false,
                ["manageScheduleEnabled"] = false,
                ["installedPlugins"] = new JsonArray(),
                ["includedBuiltinSkills"] = new JsonArray()
            }, cancellation: cancellation);

            opened = true;
        }
        else if (wanted is not null && (wanted != model || level != effort))
        {
            await Request("session.model.switchTo", new JsonObject { ["sessionId"] = session, ["modelId"] = engine.Qualified(wanted), ["reasoningEffort"] = level }, cancellation: cancellation);
            (model, effort) = (wanted, level);
        }
    }

    private async Task<bool> SignedOut(CancellationToken cancellation = default)
    {
        try
        {
            JsonElement status = await Request("auth.getStatus", [], cancellation: cancellation);
            return status.TryGetProperty("isAuthenticated", out JsonElement signed) && signed.ValueKind == JsonValueKind.False;
        }
        catch (PromptSessionException)
        {
            return false;
        }
    }

    private async Task<JsonElement> Request(string method, JsonObject parameters, Action<JsonElement>? answered = null, CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(answer);

        try
        {
            return await connection.Request(method, parameters, answered, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            Stop();
            throw new PromptSessionException("GitHub Copilot did not answer a request in time.");
        }
        catch (PromptSessionException) when (!IsRunning)
        {
            throw new PromptSessionException(await Ended());
        }
    }

    private async Task<string> Ended()
    {
        string detail = string.Empty;

        try
        {
            detail = (await errors.WaitAsync(recovery)).Trim();
        }
        catch (TimeoutException)
        {
        }

        return detail.Length > 0 ? detail : "GitHub Copilot stopped.";
    }

    private bool Event(JsonElement message, out string type, out JsonElement data)
    {
        type = string.Empty;
        data = default;

        if (!message.TryGetProperty("method", out JsonElement method) || method.GetString() != "session.event" || !message.TryGetProperty("params", out JsonElement parameters) || Text(parameters, "sessionId") != session || !parameters.TryGetProperty("event", out JsonElement happened))
        {
            return false;
        }

        type = Text(happened, "type") ?? string.Empty;
        data = happened.TryGetProperty("data", out JsonElement found) && found.ValueKind == JsonValueKind.Object ? found : default;
        return data.ValueKind == JsonValueKind.Object;
    }

    private PromptEngineEvent Happened(PromptEvent happened)
        => new() { Kind = PromptEngineEventKind.Event, Event = happened };

    private PromptEngineEvent? Spent(PromptUsage used)
        => used == new PromptUsage() ? null : Happened(new PromptUsageEvent { Usage = used });

    // A failed model call says how it failed, and the retry that follows only why it is made.
    private PromptEngineEvent Retry(PromptFailure? failure, int attempt = 1)
    {
        PromptFailure cause = failure ?? new PromptFailure { Kind = PromptFailureKind.Connection, Message = "The request to the model failed.", IsRetryable = true };

        if (cause.Kind == PromptFailureKind.Unknown && cause.Code is null)
        {
            cause = cause with { Kind = PromptFailureKind.Connection, IsRetryable = true };
        }

        return Happened(new PromptRetryEvent { Attempt = attempt, Failure = cause });
    }

    private PromptFailure Failure(JsonElement data, PromptFailure? call = null)
    {
        string? type = Text(data, "errorType");
        string? code = Text(data, "errorCode") ?? Text(data, "providerErrorCode");
        long status = Count(data, "statusCode");

        PromptFailureKind kind = (type, status) switch
        {
            _ when code == "context_length_exceeded" || call?.Kind == PromptFailureKind.ContextFull => PromptFailureKind.ContextFull,
            ("authentication" or "authorization", _) => PromptFailureKind.Authentication,
            ("quota", _) => PromptFailureKind.UsageLimit,
            ("context_limit", _) => PromptFailureKind.ContextFull,
            ("rate_limit", _) when code is "user_weekly_rate_limited" => PromptFailureKind.UsageLimit,
            ("rate_limit", _) => PromptFailureKind.RateLimit,
            (_, 401 or 403) => PromptFailureKind.Authentication,
            (_, 429) => PromptFailureKind.RateLimit,
            (_, 503 or 529) => PromptFailureKind.Overloaded,
            (_, 400 or 422) => PromptFailureKind.InvalidRequest,
            _ => PromptFailureKind.Unknown
        };

        return new PromptFailure
        {
            Kind = kind,
            Message = Text(data, "message") ?? Text(data, "errorMessage") ?? "GitHub Copilot failed.",
            Code = code ?? (status > 0 ? null : type),
            IsRetryable = kind.IsRetryable,
            ResetsAt = kind == PromptFailureKind.UsageLimit && Count(data, "retryAfterSeconds") is > 0 and long seconds ? DateTimeOffset.UtcNow.AddSeconds(seconds) : null
        };
    }

    private PromptUsage Usage(JsonElement data)
    {
        long cached = Count(data, "cacheReadTokens") + Count(data, "cachedInput");
        long input = Count(data, "inputTokens") + Count(data, "input");
        return new PromptUsage { InputTokens = Math.Max(input - cached, 0), CachedInputTokens = cached, OutputTokens = Count(data, "outputTokens") + Count(data, "output") };
    }

    // Every model call says what is left of the account's quotas, which is only worth telling when it changed.
    private IReadOnlyList<PromptWindow>? Quotas(JsonElement data)
    {
        if (!data.TryGetProperty("quotaSnapshots", out JsonElement snapshots) || snapshots.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        IReadOnlyList<PromptWindow> read = engine.Windows(snapshots);
        string now = string.Join(';', read.Select(window => $"{window.Name}={window.Used}@{window.ResetsAt}"));

        if (read.Count == 0 || now == windows)
        {
            return null;
        }

        windows = now;
        return read;
    }

    private string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private long Count(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long count) ? count : 0;
}
