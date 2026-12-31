namespace Markwardt.LiveAi;

/// <summary>
/// A Claude Code process that reads its prompts as lines on its input and writes its events as lines on its output. The model and the effort are changed while it runs, with requests on its input, instead of by starting another process.
/// </summary>
/// <param name="engine">Frames the prompts and reads what the process writes.</param>
/// <param name="process">The started process, whose streams are redirected.</param>
/// <param name="start">What the process was started for, which says the model and settings it started with.</param>
internal sealed class ClaudeProcess(ClaudeEngine engine, Process process, PromptEngineStart start) : IPromptProcess
{
    private readonly Task<string> errors = process.StandardError.ReadToEndAsync(CancellationToken.None);

    private readonly TimeSpan grace = TimeSpan.FromSeconds(3);

    private readonly TimeSpan answer = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly Func<string, IReadOnlyList<PromptEngineEvent>> reader = engine.CreateReader();

    private string? model = start.Model;

    private string? effort = start.Settings.GetValueOrDefault("effort");

    private int requests;

    private readonly object steering = new();

    private int disposed;

    private bool working;

    private bool sent;

    private readonly List<string> unread = [];

    private bool interrupting;

    private PromptUsage streamed = new();

    private PromptUsage message = new();

    private readonly IPromptLimit limit = new PromptLimit();

    // What the latest retry failed with, which a failure that says nothing of its own has.
    private PromptFailure? retried;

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

        lock (steering)
        {
            if (!working || interrupting)
            {
                return false;
            }

            unread.Add(id);
        }

        try
        {
            await Write(engine.Frame(input with { Id = id }), cancellation);
        }
        catch
        {
            lock (steering)
            {
                unread.Remove(id);
            }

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
            throw new PromptSessionException("Claude Code did not report how much of its context window is used.");
        }

        long limit = result.TryGetProperty("maxTokens", out JsonElement max) && max.ValueKind == JsonValueKind.Number && max.TryGetInt64(out long window) ? window : 0;
        return new PromptContext { Tokens = tokens, Limit = limit };
    }

    /// <inheritdoc />
    public async Task<bool> Interrupt(CancellationToken cancellation = default)
    {
        string frame = engine.InterruptFrame ?? throw new NotSupportedException($"{engine.Identifier} cannot be interrupted without ending its process.");
        string[] queued;

        lock (steering)
        {
            // An interrupt written ahead of the prompt would be ignored.
            if (!sent)
            {
                return false;
            }

            interrupting = true;
            queued = [.. unread];
        }

        // Claude Code would go on with the input it holds once interrupted, and could record it before its process is ended.
        foreach (string id in queued)
        {
            await Write(new JsonObject { ["type"] = "control_request", ["request_id"] = $"liveai-cancel-{id}", ["request"] = new JsonObject { ["subtype"] = "cancel_async_message", ["message_uuid"] = id } }.ToJsonString(), cancellation);
        }

        await Write(frame, cancellation);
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
    }

    private async IAsyncEnumerable<PromptEngineEvent> Read(string frame, string? prompt, bool compacting, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        bool completed = false;
        bool stale = false;
        bool echoed = false;

        lock (steering)
        {
            working = true;
            sent = false;
            interrupting = false;
            unread.Clear();
        }

        streamed = new PromptUsage();
        message = new PromptUsage();
        retried = null;
        PromptFailure? uncompacted = null;

        try
        {
            await Write(frame, cancellation);

            lock (steering)
            {
                sent = true;
            }

            while (await ReadLine(cancellation) is { } line)
            {
                if (Replayed(line, out string? id))
                {
                    string? recorded = null;

                    if (!echoed && (id is null || id == prompt))
                    {
                        echoed = true;
                        recorded = prompt;
                    }
                    else
                    {
                        lock (steering)
                        {
                            // A replay without an identifier is taken to be of the oldest input that waits.
                            int index = id is null ? 0 : unread.IndexOf(id);

                            if (index >= 0 && index < unread.Count)
                            {
                                recorded = unread[index];
                                unread.RemoveAt(index);
                            }
                        }
                    }

                    if (recorded is not null)
                    {
                        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Read, Text = recorded };
                    }

                    continue;
                }

                Count(line);
                List<PromptEngineEvent> parsed = [.. reader(line).Select(limit.Apply).OfType<PromptEngineEvent>().Select(Noted)];

                if (parsed.FirstOrDefault(output => output.Kind == PromptEngineEventKind.Uncompacted) is { } failing)
                {
                    uncompacted = failing.Failure;
                    parsed.Remove(failing);
                }

                // A failed compaction ends as work that was done.
                if (compacting && uncompacted is not null)
                {
                    parsed = [.. parsed.Select(output => output.Kind == PromptEngineEventKind.Finished ? new PromptEngineEvent { Kind = PromptEngineEventKind.Failed, Text = uncompacted.Message, Failure = uncompacted } : output)];
                }
                bool failed = parsed.Any(output => output.Kind == PromptEngineEventKind.Failed);

                if (failed || parsed.Any(output => output.Kind == PromptEngineEventKind.Finished))
                {
                    if (failed)
                    {
                        AddStreamed(parsed);
                    }

                    streamed = new PromptUsage();
                    message = new PromptUsage();

                    lock (steering)
                    {
                        completed = failed || unread.Count == 0;
                        stale = completed && unread.Count > 0;
                        working = !completed;
                        sent = !completed;
                    }
                }

                foreach (PromptEngineEvent output in parsed.Where(output => completed || output.Kind != PromptEngineEventKind.Finished))
                {
                    yield return output;
                }

                if (completed)
                {
                    yield break;
                }
            }

            await process.WaitForExitAsync(cancellation);
            string detail = (await errors).Trim();
            completed = true;
            List<PromptEngineEvent> ending = [new PromptEngineEvent { Kind = PromptEngineEventKind.Failed, Text = detail.Length > 0 ? detail : $"{engine.Identifier} stopped." }];
            AddStreamed(ending);

            foreach (PromptEngineEvent output in ending)
            {
                yield return output;
            }
        }
        finally
        {
            lock (steering)
            {
                working = false;
                sent = false;
            }

            if (!completed || stale)
            {
                Stop();
            }
        }
    }

    // A turn that is interrupted or dies reports less than it used, or nothing, so what its stream said is counted too.
    private void Count(string line)
    {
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
                streamed = streamed.Plus(message);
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

    private long Tokens(JsonElement usage, string name)
        => usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long count) ? count : 0;

    private void AddStreamed(List<PromptEngineEvent> events)
    {
        PromptUsage seen = streamed.Plus(message);

        if (seen is { InputTokens: 0, CachedInputTokens: 0, OutputTokens: 0 })
        {
            return;
        }

        int index = events.FindIndex(output => output.Event is PromptUsageEvent);

        if (index < 0)
        {
            events.Insert(0, new PromptEngineEvent { Kind = PromptEngineEventKind.Event, Event = new PromptUsageEvent { Usage = seen } });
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
            Stop();
            throw new PromptSessionException($"{engine.Identifier} did not answer a request in time.");
        }

        string detail = (await errors).Trim();
        throw new PromptSessionException(detail.Length > 0 ? detail : $"{engine.Identifier} stopped.");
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
                throw new PromptSessionException(response.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.String && error.GetString() is { Length: > 0 } text ? text : $"{engine.Identifier} refused a request.");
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
