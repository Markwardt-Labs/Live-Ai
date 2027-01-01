namespace Markwardt.LiveAi;

/// <summary>
/// A Claude Code process that reads its prompts as lines on its input and writes its events as lines on its output. The model and the effort are changed while it runs, with requests on its input, instead of by starting another process.
/// </summary>
/// <param name="engine">Frames the prompts and reads what the process writes.</param>
/// <param name="process">The started process, whose streams are redirected.</param>
/// <param name="start">What the process was started for, which says the model and settings it started with.</param>
internal sealed class ClaudeProcess(ClaudeEngine engine, Process process, PromptEngineStart start) : IPromptProcess
{
    private readonly IProcessHost host = new ProcessHost(engine.Identifier, process);

    private readonly ITurnTracker turn = new TurnTracker();

    // What the stream said of the calls of the model that ended.
    private readonly ITurnReport report = new TurnReport();

    private readonly TimeSpan answer = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly Func<string, IReadOnlyList<PromptEngineEvent>> reader = engine.CreateReader();

    private string? model = start.Model;

    private string? effort = start.Settings.GetValueOrDefault("effort");

    private string? conversation = start.AiSessionId;

    private int requests;

    private readonly TimeSpan reason = TimeSpan.FromSeconds(5);

    // The request for the state of the servers that is not answered yet.
    private string? asking;

    // What the stream said of the call of the model that runs.
    private PromptUsage message = new();

    // The message the usage was last counted of, without the stream.
    private string? counted;

    private readonly IPromptLimit limit = new PromptLimit();

    // What the latest retry failed with, which a failure that says nothing of its own has.
    private PromptFailure? retried;

    /// <inheritdoc />
    public bool IsRunning => host.IsRunning;

    /// <inheritdoc />
    public bool HasDied => host.HasDied;

    /// <inheritdoc />
    public string? Conversation => conversation;

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Run(PromptInput input, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        await Retune(input.Model, input.Settings.GetValueOrDefault("effort"), cancellation);

        await foreach (PromptEngineEvent output in Read(engine.Frame(input), input.Id, false, cancellation))
        {
            yield return output;
        }
    }

    /// <inheritdoc />
    public async Task<bool> Steer(PromptInput input, CancellationToken cancellation = default)
    {
        string id = input.Id ?? Guid.NewGuid().ToString();

        if (await turn.Add(id, id, input.Work, input.IsDiscardable, cancellation) is not { } added)
        {
            return false;
        }

        try
        {
            await Write(engine.Frame(input with { Id = id }), cancellation);
            turn.Accept(added);
        }
        catch
        {
            turn.Drop(added);
            throw;
        }

        return true;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEngineEvent> Compact([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        await foreach (PromptEngineEvent output in Read(engine.Frame(new PromptInput { Text = "/compact", Model = model ?? string.Empty }), null, true, cancellation))
        {
            yield return output;
        }
    }

    /// <inheritdoc />
    public async Task<PromptContext> GetContext(CancellationToken cancellation = default)
    {
        JsonElement result = await Control("get_context_usage", [], cancellation);

        if (!result.TryGetProperty("totalTokens", out JsonElement used) || used.ValueKind != JsonValueKind.Number || !used.TryGetInt64(out long tokens))
        {
            throw new PromptException("Claude Code did not report how much of its context window is used.");
        }

        long? limit = result.TryGetProperty("maxTokens", out JsonElement max) && max.ValueKind == JsonValueKind.Number && max.TryGetInt64(out long window) && window > 0 ? window : null;
        return new PromptContext { Tokens = tokens, Limit = limit };
    }

    /// <inheritdoc />
    public async Task<bool> Interrupt(CancellationToken cancellation = default)
    {
        string frame = engine.InterruptFrame ?? throw new NotSupportedException($"{engine.Identifier} cannot be interrupted without ending its process.");
        TurnInterrupt interrupt = turn.Interrupt();

        if (interrupt != TurnInterrupt.Now)
        {
            return interrupt == TurnInterrupt.Later;
        }

        // Claude Code would go on with the input it holds once interrupted, and could record it before its process is ended.
        foreach (string? id in turn.Waiting.Select(input => input.Name))
        {
            await Write(new JsonObject { ["type"] = "control_request", ["request_id"] = $"liveai-cancel-{id}", ["request"] = new JsonObject { ["subtype"] = "cancel_async_message", ["message_uuid"] = id } }.ToJsonString(), cancellation);
        }

        await Write(frame, cancellation);
        return true;
    }

    /// <inheritdoc />
    public void Stop()
        => host.Stop();

    /// <inheritdoc />
    public ValueTask DisposeAsync()
        => host.DisposeAsync();

    private async IAsyncEnumerable<PromptEngineEvent> Read(string frame, string? prompt, bool compacting, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        turn.Begin();
        report.Begin();
        message = new PromptUsage();
        retried = null;
        PromptFailure? uncompacted = null;

        try
        {
            turn.Send(prompt, !compacting);
            await Write(frame, cancellation);

            if (turn.Start(prompt))
            {
                await Interrupt(cancellation);
            }

            while (await ReadLine(cancellation) is { } line)
            {
                if (Replayed(line, out string? id))
                {
                    if (turn.Record(id) is { } recorded)
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Read, Text = recorded };
                    }

                    continue;
                }

                Count(line);

                if (IsMissingServer(line))
                {
                    asking = $"liveai-{Interlocked.Increment(ref requests)}";
                    await Write(new JsonObject { ["type"] = "control_request", ["request_id"] = asking, ["request"] = new JsonObject { ["subtype"] = "mcp_status" } }.ToJsonString(), cancellation);
                }

                if (IsServerAnswer(line))
                {
                    asking = null;
                }

                List<PromptEngineEvent> parsed = [.. reader(line).Select(limit.Apply).OfType<PromptEngineEvent>().Select(Noted)];

                if (parsed.FirstOrDefault(output => output.Kind == PromptEngineEventKind.Uncompacted) is { } failing)
                {
                    uncompacted = failing.Failure;
                    parsed.Remove(failing);
                }

                // A failed compaction ends as work that was done.
                if (compacting && uncompacted is not null)
                {
                    parsed = [.. parsed.Select(output => output.Kind == PromptEngineEventKind.Finished ? PromptEngineEvent.Failed(uncompacted) : output)];
                }

                bool failed = parsed.Any(output => output.Kind == PromptEngineEventKind.Failed);

                if (failed || parsed.Any(output => output.Kind == PromptEngineEventKind.Finished))
                {
                    if (failed)
                    {
                        AddStreamed(parsed);
                    }

                    report.Begin();
                    message = new PromptUsage();

                    // Claude Code works on input it holds after the end of a turn, unless that failed. An interrupt took the input back.
                    turn.Complete(!failed, false);
                }

                bool over = turn.State == TurnState.Done;

                if (over)
                {
                    parsed.InsertRange(0, await ReadServerAnswer(cancellation));
                }

                foreach (PromptEngineEvent output in parsed.Where(output => over || output.Kind != PromptEngineEventKind.Finished))
                {
                    yield return output;
                }

                if (over)
                {
                    yield break;
                }
            }

            PromptFailure ended = await host.Ended(cancellation);
            Stop();
            turn.Complete();
            report.Add(message);

            foreach (PromptEngineEvent output in report.Failed(ended))
            {
                yield return output;
            }
        }
        finally
        {
            bool isHolding = turn.Waiting.Count > 0;
            turn.End();

            // It may still run input it holds, whose output would be taken for that of the next prompt.
            if (isHolding || !turn.IsReusable)
            {
                Stop();
            }
        }
    }

    // Whether the line that opens a turn names a server of the application that is not connected.
    private bool IsMissingServer(string line)
    {
        if (!line.Contains("\"mcp_servers\"", StringComparison.Ordinal) || start.Servers.All(server => server.Tools is not null))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            return Value(root, "type") == "system" && Value(root, "subtype") == "init" && root.GetProperty("mcp_servers").EnumerateArray().Any(found => Value(found, "status") != "connected" && start.Servers.Any(server => server.Tools is null && server.Name == Value(found, "name")));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return false;
        }
    }

    private bool IsServerAnswer(string line)
        => asking is not null && line.Contains("\"control_response\"", StringComparison.Ordinal) && line.Contains($"\"{asking}\"", StringComparison.Ordinal);

    // A short turn can end before Claude Code has said why a server is missing, which belongs to that turn.
    private async Task<IReadOnlyList<PromptEngineEvent>> ReadServerAnswer(CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(reason);

        try
        {
            while (asking is not null && await ReadLine(limit.Token) is { } line)
            {
                if (IsServerAnswer(line))
                {
                    asking = null;
                    return reader(line);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
        }

        return [];
    }

    private string? Value(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // A turn that is interrupted or dies reports less than it used, or nothing, so what its stream said is counted too.
    private void Count(string line)
    {
        if (!start.IsDetailReported)
        {
            CountMessage(line);
            return;
        }

        if (!line.Contains("\"message_start\"", StringComparison.Ordinal) && !line.Contains("\"message_delta\"", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type) || type.GetString() != "stream_event" || !root.TryGetProperty("event", out JsonElement happened) || !happened.TryGetProperty("type", out JsonElement kind))
            {
                return;
            }

            if (kind.GetString() == "message_start" && happened.TryGetProperty("message", out JsonElement started) && started.TryGetProperty("usage", out JsonElement first))
            {
                report.Add(message);
                message = new PromptUsage { InputTokens = Tokens(first, "input_tokens") + Tokens(first, "cache_creation_input_tokens"), CachedInputTokens = Tokens(first, "cache_read_input_tokens"), OutputTokens = Tokens(first, "output_tokens") };
            }
            else if (kind.GetString() == "message_delta" && happened.TryGetProperty("usage", out JsonElement last))
            {
                message = message with { OutputTokens = Math.Max(message.OutputTokens, Tokens(last, "output_tokens")) };
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
        }
    }

    // Without the stream, every block of a message comes as a line that repeats what the call of the model used so far.
    private void CountMessage(string line)
    {
        if (!line.Contains("\"assistant\"", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (Value(root, "type") != "assistant" || !root.TryGetProperty("message", out JsonElement written) || !written.TryGetProperty("usage", out JsonElement used))
            {
                return;
            }

            if (Value(written, "id") is not { } id || id != counted)
            {
                report.Add(message);
                message = new PromptUsage();
                counted = Value(written, "id");
            }

            message = new PromptUsage { InputTokens = Tokens(used, "input_tokens") + Tokens(used, "cache_creation_input_tokens"), CachedInputTokens = Tokens(used, "cache_read_input_tokens"), OutputTokens = Math.Max(message.OutputTokens, Tokens(used, "output_tokens")) };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
        }
    }

    private long Tokens(JsonElement usage, string name)
        => usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long count) ? count : 0;

    private void AddStreamed(List<PromptEngineEvent> events)
    {
        PromptUsage seen = report.Total.Plus(message);

        if (seen == new PromptUsage())
        {
            return;
        }

        int index = events.FindIndex(output => output.Event is PromptUsageEvent);

        if (index < 0)
        {
            events.Insert(0, PromptEngineEvent.Happened(new PromptUsageEvent { Usage = seen }));
            return;
        }

        PromptUsageEvent reported = (PromptUsageEvent)events[index].Event!;
        events[index] = events[index] with { Event = reported with { Usage = reported.Usage with { InputTokens = Math.Max(reported.Usage.InputTokens, seen.InputTokens), CachedInputTokens = Math.Max(reported.Usage.CachedInputTokens, seen.CachedInputTokens), OutputTokens = Math.Max(reported.Usage.OutputTokens, seen.OutputTokens) } } };
    }

    private bool Replayed(string line, out string? id)
    {
        id = null;

        if (!line.Contains("\"isReplay\"", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type) || type.GetString() != "user" || !root.TryGetProperty("isReplay", out JsonElement replay) || replay.ValueKind != JsonValueKind.True)
            {
                return false;
            }

            id = root.TryGetProperty("uuid", out JsonElement uuid) && uuid.ValueKind == JsonValueKind.String ? uuid.GetString() : null;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task Retune(string wantedModel, string? wantedEffort, CancellationToken cancellation = default)
    {
        if (wantedModel != model)
        {
            await Control("set_model", new JsonObject { ["model"] = wantedModel }, cancellation);
            model = wantedModel;
        }

        if (wantedEffort is not null && wantedEffort != effort)
        {
            await Control("apply_flag_settings", new JsonObject { ["settings"] = new JsonObject { ["effortLevel"] = wantedEffort } }, cancellation);
            effort = wantedEffort;
        }
    }

    private async Task<JsonElement> Control(string subtype, JsonObject arguments, CancellationToken cancellation = default)
    {
        string id = $"liveai-{Interlocked.Increment(ref requests)}";
        JsonObject request = new() { ["subtype"] = subtype };

        foreach ((string name, JsonNode? value) in arguments.ToArray())
        {
            arguments.Remove(name);
            request[name] = value;
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(answer);

        try
        {
            await Write(new JsonObject { ["type"] = "control_request", ["request_id"] = id, ["request"] = request }.ToJsonString(), limit.Token);

            while (await ReadLine(limit.Token) is { } line)
            {
                if (Response(line, id) is { } response)
                {
                    return response;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new PromptException(host.Unanswered());
        }

        PromptFailure ended = await host.Ended(cancellation);
        Stop();
        throw new PromptException(ended);
    }

    private JsonElement? Response(string line, string id)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type) || type.GetString() != "control_response" || !root.TryGetProperty("response", out JsonElement response) || response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("request_id", out JsonElement found) || found.GetString() != id)
            {
                return null;
            }

            if (response.TryGetProperty("subtype", out JsonElement subtype) && subtype.GetString() == "error")
            {
                throw new PromptException(response.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.String && error.GetString() is { Length: > 0 } text ? text : $"{engine.Identifier} refused a request.");
            }

            return response.TryGetProperty("response", out JsonElement result) && result.ValueKind == JsonValueKind.Object ? result.Clone() : JsonDocument.Parse("{}").RootElement.Clone();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private PromptEngineEvent Noted(PromptEngineEvent output)
    {
        switch (output.Event)
        {
            case PromptRetryEvent retry:
                retried = retry.Failure;
                break;
            // Claude Code stays on the other model, so the chosen one is set again with the next prompt.
            case PromptModelChangedEvent { Reason: "refusal" }:
                model = null;
                break;
            case PromptDeltaEvent or PromptThinkingEvent or PromptToolCallEvent:
                retried = null;
                break;
        }

        if (output.Kind is PromptEngineEventKind.Reply or PromptEngineEventKind.Working)
        {
            retried = null;
        }

        return output is { Kind: PromptEngineEventKind.Failed, Cause.Kind: PromptFailureKind.Unknown } && retried is { Kind: PromptFailureKind.Connection }
            ? output with { Failure = output.Cause with { Kind = PromptFailureKind.Connection, IsRetryable = true } }
            : output;
    }

    private async Task<string?> ReadLine(CancellationToken cancellation = default)
    {
        string? line = await process.StandardOutput.ReadLineAsync(cancellation);

        if (line is not null)
        {
            start.Trace?.Received(line);
            conversation ??= engine.Conversation(line);
        }

        return line;
    }

    private async Task Write(string frame, CancellationToken cancellation = default)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            start.Trace?.Sent(frame);
            await process.StandardInput.WriteLineAsync(frame.AsMemory(), cancellation);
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
