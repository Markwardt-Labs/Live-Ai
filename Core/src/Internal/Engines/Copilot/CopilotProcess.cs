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
    /// <exception cref="PromptException">The request was refused, or the process stopped.</exception>
    Task<JsonElement> Call(string method, JsonObject parameters, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="engine">Describes the session and reads what it reports.</param>
/// <param name="process">The started process, whose streams are redirected.</param>
/// <param name="start">What the process was started for.</param>
internal sealed class CopilotProcess(CopilotEngine engine, Process process, PromptEngineStart start) : ICopilotProcess
{
    private readonly IProcessHost host = new ProcessHost(engine.Identifier, process);

    private readonly ITurnTracker turn = new TurnTracker();

    private readonly ITurnReport report = new TurnReport();

    private readonly ICopilotConnection connection = new CopilotConnection(process.StandardInput.BaseStream, process.StandardOutput.BaseStream, start.Trace);

    private readonly IPromptSchema schemas = new PromptSchema();

    private readonly TimeSpan answer = TimeSpan.FromSeconds(60);

    // How long a turn that reported an error is given to recover or end by itself.
    private readonly TimeSpan recovery = TimeSpan.FromSeconds(5);

    private string? session = start.AiSessionId;

    // The one that is asked for, which Copilot can have made when its answer did not come.
    private string? conversation = start.AiSessionId;

    private string? model;

    private string? effort;

    private bool connected;

    private bool opened;

    private volatile bool compacting;

    private string? windows;

    private PromptContext? context;

    /// <inheritdoc />
    public bool IsRunning => host.IsRunning;

    /// <inheritdoc />
    public bool HasDied => host.HasDied;

    /// <inheritdoc />
    public string? Conversation => conversation;

    /// <inheritdoc />
    public async Task<JsonElement> Call(string method, JsonObject parameters, CancellationToken cancellation = default)
    {
        await Connect(cancellation);
        return await Request(method, parameters, cancellation: cancellation);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Run(PromptInput prompt, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        bool asked = false;
        turn.Begin();
        report.Begin();

        try
        {
            await Open(prompt, cancellation);
            turn.Send(prompt.Id);

            IReadOnlyList<JsonElement> earlier = connection.Drain();
            // Copilot tells the model nothing of an interrupt, and the model would then finish what was stopped before anything else.
            PromptInput given = await engine.WasInterrupted(session!, cancellation) ? prompt with { Notes = [.. prompt.Notes, engine.Interrupted] } : prompt;
            JsonObject parameters = Message(given, "enqueue");

            if (prompt.Schema is not null && engine.FollowsSchemas(prompt.Model))
            {
                parameters["responseFormat"] = new JsonObject { ["type"] = "json_schema", ["jsonSchema"] = new JsonObject { ["name"] = "response", ["strict"] = true, ["schema"] = JsonNode.Parse(prompt.Schema) } };
            }
            else if (prompt.Schema is not null)
            {
                asked = true;
                parameters["displayPrompt"] = prompt.Text;
                parameters["prompt"] = $"{parameters["prompt"]}\n\nAnswer with a single JSON object that follows this JSON Schema and nothing else: no code fence and no commentary.\n{prompt.Schema}";
            }

            JsonElement sent = await Request("session.send", parameters, cancellation: cancellation);

            if (turn.Start(Text(sent, "messageId")))
            {
                await Interrupt(cancellation);
            }

            yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = session! };

            foreach (PromptEngineEvent output in earlier.SelectMany(Server))
            {
                yield return output;
            }

            await foreach (PromptEngineEvent output in Consume(cancellation))
            {
                yield return asked && output.Kind == PromptEngineEventKind.Reply ? output with { Text = schemas.Bare(output.Text) } : output;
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
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(answer);
            await connection.Request("session.send", Message(input, "immediate"), result => turn.Accept(added, Text(result, "messageId")), limit.Token);
            return true;
        }
        catch (PromptException)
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
            // Input without a name cannot be seen to be recorded, so nothing waits for it.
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
            await Open(null, cancellation);

            foreach (PromptEngineEvent output in connection.Drain().SelectMany(Server))
            {
                yield return output;
            }

            compacting = true;
            turn.Send(takesInput: false);

            // The answer comes when the summary has been written, which a large conversation takes a while for.
            Task<JsonElement> request = connection.Request("session.history.compact", new JsonObject { ["sessionId"] = session }, cancellation: cancellation);
            PromptFailure? failure = null;

            if (turn.Start())
            {
                await Interrupt(cancellation);
            }

            while (true)
            {
                using CancellationTokenSource reading = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                Task<JsonElement?> next = connection.Next(reading.Token);

                // The answer can be seen before what was reported ahead of it, which is still read.
                if (await Task.WhenAny(next, request) == request)
                {
                    await reading.CancelAsync();
                }

                if (await Taken(next, cancellation) is not { } message)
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
                else if (type == "session.mcp_server_status_changed")
                {
                    foreach (PromptEngineEvent output in Server(message))
                    {
                        yield return output;
                    }
                }
                else if (type == "session.compaction_complete" && data.TryGetProperty("compactionTokensUsed", out JsonElement tokens) && tokens.ValueKind == JsonValueKind.Object)
                {
                    report.Add(Usage(tokens));
                }
            }

            JsonElement result = default;
            PromptFailure? refused = null;

            try
            {
                result = await request;
            }
            catch (PromptException exception)
            {
                refused = failure ?? (connection.IsClosed ? await Ended() : exception.Failure);
            }

            turn.Complete();

            if (refused is null && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("success", out JsonElement success) && success.ValueKind == JsonValueKind.False)
            {
                refused = failure ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = "Copilot could not compact the conversation." };
            }

            if (refused is not null)
            {
                foreach (PromptEngineEvent output in report.Failed(refused))
                {
                    yield return output;
                }
            }
            else
            {
                if (report.Total != new PromptUsage())
                {
                    yield return PromptEngineEvent.Happened(new PromptUsageEvent { Usage = report.Total });
                }

                yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Session, Text = session! };
                yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Finished };
            }
        }
        finally
        {
            compacting = false;
            Finish();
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
            ? new PromptContext { Tokens = Count(info, "totalTokens"), Limit = Known(Count(info, "promptTokenLimit")) }
            : context ?? new PromptContext { Tokens = 0 };
    }

    /// <inheritdoc />
    public async Task<bool> Interrupt(CancellationToken cancellation = default)
    {
        TurnInterrupt interrupt = turn.Interrupt();

        if (interrupt != TurnInterrupt.Now)
        {
            return interrupt == TurnInterrupt.Later;
        }

        bool compaction = compacting;

        // The turn ending is what counts, so the answer is waited for only a moment.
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
        => host.Stop();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await host.DisposeAsync();

        if (start.IsEphemeral && session is not null)
        {
            engine.Discard(session);
        }
    }

    // Copilot may still be busy with a turn that was left before its end.
    private void Finish()
    {
        // The tool would go on with a note it still holds, and nothing would read that.
        bool isHolding = turn.Waiting.Any(input => input.IsDiscardable);
        turn.End();

        if (isHolding || !turn.IsReusable)
        {
            Stop();
        }
    }

    private async IAsyncEnumerable<PromptEngineEvent> Consume([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        PromptFailure? failure = null;
        PromptFailure? error = null;
        int attempts = 0;
        bool aborted = false;
        bool idle = false;

        while (true)
        {
            JsonElement? message;
            bool waited = false;

            using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                // A turn that does not end after an error, or an input that never gets recorded, is not waited for.
                if (error is not null || idle)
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

            if (message is null && waited && error is null)
            {
                ClearQueue();
                turn.Complete();

                foreach (PromptEngineEvent output in report.Finished())
                {
                    yield return output;
                }

                yield break;
            }

            if (message is null)
            {
                PromptFailure cause = error ?? await Ended();
                Stop();
                turn.Complete();

                foreach (PromptEngineEvent output in report.Failed(cause))
                {
                    yield return output;
                }

                yield break;
            }

            // Subagents are switched off; what one would report is not the answer.
            if (!Event(message.Value, out string type, out JsonElement data) || message.Value.GetProperty("params").GetProperty("event").TryGetProperty("agentId", out _))
            {
                continue;
            }

            idle = false;

            switch (type)
            {
                case "permission.requested":
                    await Permit(data, cancellation);
                    break;
                case "user.message":
                    if (Text(data, "messageId") is { } recorded && turn.Record(recorded) is { } read)
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Read, Text = read };
                    }

                    break;
                case "assistant.message_delta" when Text(data, "deltaContent") is { } delta:
                    yield return PromptEngineEvent.Happened(new PromptDeltaEvent { Text = delta });
                    break;
                case "assistant.reasoning_delta" when Text(data, "deltaContent") is { } thought:
                    yield return PromptEngineEvent.Happened(new PromptThinkingEvent { Text = thought });
                    break;
                case "assistant.message":
                    (error, attempts) = (null, 0);

                    if (Text(data, "content") is { } reply && !string.IsNullOrWhiteSpace(reply))
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = reply };
                    }

                    break;
                case "tool.execution_start":
                    yield return PromptEngineEvent.Happened(engine.ToolCall(data));
                    break;
                case "tool.execution_complete":
                    yield return PromptEngineEvent.Happened(engine.ToolResult(data));
                    break;
                case "assistant.usage":
                    report.Add(Usage(data));

                    if (Quotas(data) is { } changed)
                    {
                        yield return PromptEngineEvent.Happened(new PromptWindowsEvent { Windows = changed });
                    }

                    break;
                case "session.usage_info":
                    context = new PromptContext { Tokens = Count(data, "currentTokens"), Limit = Known(Count(data, "tokenLimit")) };
                    break;
                case "session.mcp_server_status_changed":
                    foreach (PromptEngineEvent output in Server(message.Value))
                    {
                        yield return output;
                    }

                    break;
                case "session.compaction_start":
                    yield return PromptEngineEvent.Happened(new PromptNoticeEvent { Text = engine.Compacting });
                    break;
                case "session.compaction_complete" when data.TryGetProperty("compactionTokensUsed", out JsonElement tokens) && tokens.ValueKind == JsonValueKind.Object:
                    report.Add(Usage(tokens));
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
                    yield return PromptEngineEvent.Happened(new PromptModelChangedEvent { From = Text(data, "previousModel"), To = other, Reason = cause });
                    break;
                case "session.error":
                    error = Failure(data, failure);

                    // Input that waits would be run by the tool although the library takes the work for failed.
                    if (turn.IsPromptUnread || turn.Waiting.Count > 0)
                    {
                        ClearQueue();
                    }

                    break;
                case "abort":
                    aborted = true;
                    break;
                case "session.idle":
                    aborted |= data.TryGetProperty("aborted", out JsonElement stopped) && stopped.ValueKind == JsonValueKind.True;

                    // Input given as the turn ended starts another one, which belongs to this work.
                    if (!aborted && error is null && (turn.IsPromptUnread || !turn.Complete(true)))
                    {
                        idle = true;
                        break;
                    }

                    turn.Complete();

                    foreach (PromptEngineEvent output in error is not null && !aborted ? report.Failed(error) : report.Finished())
                    {
                        yield return output;
                    }

                    yield break;
            }
        }
    }

    private async Task<JsonElement?> Taken(Task<JsonElement?> next, CancellationToken cancellation = default)
    {
        try
        {
            return await next;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return null;
        }
    }

    private IReadOnlyList<PromptEngineEvent> Server(JsonElement message)
        => Event(message, out string type, out JsonElement data) && type == "session.mcp_server_status_changed" ? PromptEngineEvent.Server(Text(data, "serverName"), Text(data, "status"), Text(data, "error")) : [];

    private void ClearQueue()
        => _ = connection.Request("session.queue.clear", new JsonObject { ["sessionId"] = session }, cancellation: CancellationToken.None).ContinueWith(static task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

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
            conversation = id;

            try
            {
                await Request(session is null ? "session.create" : "session.resume", parameters, cancellation: cancellation);
            }
            catch (PromptException exception) when (IsRunning)
            {
                throw await SignedOut(cancellation) ? new PromptException(new PromptFailure { Kind = PromptFailureKind.Authentication, Message = exception.Message, IsRetryable = false }) : exception;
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
        else if (prompt is not null && wanted is not null && (wanted != model || level != effort))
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
        catch (PromptException)
        {
            return false;
        }
    }

    private async Task<JsonElement> Request(string method, JsonObject parameters, CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(answer);

        try
        {
            return await connection.Request(method, parameters, cancellation: limit.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new PromptException(host.Unanswered());
        }
        catch (PromptException) when (connection.IsClosed || !IsRunning)
        {
            throw new PromptException(await Ended());
        }
    }

    private async Task<PromptFailure> Ended()
    {
        PromptFailure ended = await host.Ended();
        Stop();
        return ended;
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

    // A failed model call says how it failed, and the retry that follows only why it is made.
    private PromptEngineEvent Retry(PromptFailure? failure, int attempt = 1)
    {
        PromptFailure cause = failure ?? new PromptFailure { Kind = PromptFailureKind.Connection, Message = "The request to the model failed.", IsRetryable = true };

        if (cause.Kind == PromptFailureKind.Unknown && cause.Code is null)
        {
            cause = cause with { Kind = PromptFailureKind.Connection, IsRetryable = true };
        }

        return PromptEngineEvent.Happened(new PromptRetryEvent { Attempt = attempt, Failure = cause });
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

    private long? Known(long size)
        => size > 0 ? size : null;

    private long Count(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long count) ? count : 0;
}
