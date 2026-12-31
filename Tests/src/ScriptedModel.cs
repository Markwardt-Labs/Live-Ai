namespace Markwardt.LiveAi.Tests;

/// <summary>
/// A model on this computer for the installed tools, which speaks the API of each of them (Anthropic's messages, OpenAI's responses and OpenAI's chat completions, and Ollama's model list) and does what the marker in the newest input says.
/// </summary>
internal sealed class ScriptedModel : IAsyncDisposable
{
    private readonly HttpListener listener = new();

    private readonly object gate = new();

    private readonly Task serving;

    private readonly Regex marker = new("mk-[a-z]+-[a-z]+", RegexOptions.CultureInvariant);

    private IReadOnlyList<string> seen = [];

    private IReadOnlyList<string> offered = [];

    private string longestResult = string.Empty;

    private string conversation = string.Empty;

    private readonly TaskCompletionSource closing = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private TaskCompletionSource? holding;

    private volatile bool isHeld;

    private int calls;

    private readonly Dictionary<string, int> refusals = [];

    public ScriptedModel()
    {
        TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Url = $"http://127.0.0.1:{port}";
        Port = port;
        listener.Prefixes.Add($"{Url}/");
        listener.Start();
        serving = Task.Run(Serve);
    }

    public string Url { get; }

    public int Port { get; }

    /// <summary>
    /// Gets or sets a value indicating whether every request of the conversation is answered with a failure.
    /// </summary>
    public bool IsBroken { get; set; }

    public IReadOnlyList<string> Seen
    {
        get
        {
            lock (gate)
            {
                return seen;
            }
        }
    }

    /// <summary>
    /// Gets the latest request of the conversation, as it was sent.
    /// </summary>
    public string Conversation
    {
        get
        {
            lock (gate)
            {
                return conversation;
            }
        }
    }

    public string LongestResult
    {
        get
        {
            lock (gate)
            {
                return longestResult;
            }
        }
    }

    /// <summary>
    /// Gets the names of the tools the latest request of the conversation offered the model.
    /// </summary>
    public IReadOnlyList<string> Offered
    {
        get
        {
            lock (gate)
            {
                return offered;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a request is being held back.
    /// </summary>
    public bool IsHeld => isHeld;

    /// <summary>
    /// Leaves every request unanswered until <see cref="Resume" />.
    /// </summary>
    public void Hold()
        => holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Resume()
    {
        holding?.TrySetResult();
        holding = null;
    }

    public async ValueTask DisposeAsync()
    {
        closing.TrySetResult();
        listener.Close();
        await serving;
    }

    private async Task Serve()
    {
        while (true)
        {
            HttpListenerContext context;

            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            _ = Task.Run(() => Handle(context));
        }
    }

    private async Task Handle(HttpListenerContext context)
    {
        try
        {
            string path = context.Request.Url!.AbsolutePath;
            Stream input = context.Request.Headers["Content-Encoding"] == "gzip" ? new GZipStream(context.Request.InputStream, CompressionMode.Decompress) : context.Request.InputStream;
            string text = context.Request.HasEntityBody ? await new StreamReader(input, Encoding.UTF8).ReadToEndAsync() : string.Empty;

            if (context.Request.HttpMethod == "POST" && path is "/v1/messages" or "/v1/responses" or "/v1/chat/completions" && holding is { } held)
            {
                isHeld = true;
                await Task.WhenAny(held.Task, closing.Task);
            }

            // Requests without the session's tools are the tool's own.
            if (path is "/v1/messages" or "/v1/responses" or "/v1/chat/completions" && text.Contains("gate", StringComparison.Ordinal))
            {
                lock (gate)
                {
                    conversation = text;
                }
            }

            switch (context.Request.HttpMethod, path)
            {
                case ("GET", "/api/tags"):
                    await Json(context, 200, """{"models":[{"name":"fake-model","capabilities":["completion","tools"]}]}""");
                    break;
                case ("GET", "/api/ps"):
                    await Json(context, 200, """{"models":[]}""");
                    break;
                case ("GET", "/v1/responses"):
                    await Json(context, 426, "{}");
                    break;
                case ("POST", "/v1/messages/count_tokens"):
                    await Json(context, 200, """{"input_tokens":10}""");
                    break;
                case ("POST", "/v1/messages"):
                    await Anthropic(context, JsonDocument.Parse(text).RootElement);
                    break;
                case ("POST", "/v1/responses"):
                    await Responses(context, JsonDocument.Parse(text).RootElement);
                    break;
                case ("POST", "/v1/chat/completions"):
                    await Completions(context, JsonDocument.Parse(text).RootElement);
                    break;
                default:
                    await Json(context, 404, "{}");
                    break;
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or IOException or ObjectDisposedException)
        {
        }
    }

    private async Task Anthropic(HttpListenerContext context, JsonElement body)
    {
        List<Item> items = [];
        List<string> tools = body.TryGetProperty("tools", out JsonElement listed) ? [.. listed.EnumerateArray().Select(tool => tool.GetProperty("name").GetString()!)] : [];

        foreach (JsonElement message in body.GetProperty("messages").EnumerateArray())
        {
            bool user = message.GetProperty("role").GetString() == "user";
            JsonElement content = message.GetProperty("content");

            if (content.ValueKind == JsonValueKind.String)
            {
                items.Add(new Item(user, false, content.GetString()!));
                continue;
            }

            foreach (JsonElement block in content.EnumerateArray())
            {
                string? kind = block.GetProperty("type").GetString();

                // Claude Code gives input that was added while a tool ran as part of the tool's result.
                items.Add(kind == "tool_result" ? new Item(false, true, block.GetRawText()) : new Item(user, false, kind == "text" ? block.GetProperty("text").GetString()! : string.Empty));
            }
        }

        Turn turn = Decide(items, tools);

        if (turn.Failure is { } failure)
        {
            context.Response.Headers["retry-after"] = "0";
            await Json(context, failure.Status, new JsonObject { ["type"] = "error", ["error"] = new JsonObject { ["type"] = failure.Anthropic, ["message"] = failure.Message } }.ToJsonString());
            return;
        }

        string model = body.GetProperty("model").GetString()!;
        JsonObject block0 = turn.Tool is null ? new JsonObject { ["type"] = "text", ["text"] = string.Empty } : new JsonObject { ["type"] = "tool_use", ["id"] = $"toolu_{Interlocked.Increment(ref calls)}", ["name"] = turn.Tool, ["input"] = new JsonObject() };
        JsonObject delta = turn.Tool is null ? new JsonObject { ["type"] = "text_delta", ["text"] = turn.Text } : new JsonObject { ["type"] = "input_json_delta", ["partial_json"] = turn.Text };

        List<(JsonObject Block, JsonObject Delta)> blocks = [.. (turn.Thoughts ?? []).Select(thought => (new JsonObject { ["type"] = "thinking", ["thinking"] = string.Empty, ["signature"] = string.Empty }, new JsonObject { ["type"] = "thinking_delta", ["thinking"] = thought })), (block0, delta)];
        (string?, JsonObject?)[] written = [.. blocks.SelectMany((block, index) =>
        {
            List<(string?, JsonObject?)> events = [("content_block_start", new JsonObject { ["type"] = "content_block_start", ["index"] = index, ["content_block"] = block.Block }), ("content_block_delta", new JsonObject { ["type"] = "content_block_delta", ["index"] = index, ["delta"] = block.Delta })];

            if (block.Delta["type"]!.GetValue<string>() == "thinking_delta")
            {
                events.Add(("content_block_delta", new JsonObject { ["type"] = "content_block_delta", ["index"] = index, ["delta"] = new JsonObject { ["type"] = "signature_delta", ["signature"] = "signed" } }));
            }

            events.Add(("content_block_stop", new JsonObject { ["type"] = "content_block_stop", ["index"] = index }));
            return events;
        })];

        await Events(context, [
            ("message_start", new JsonObject { ["type"] = "message_start", ["message"] = new JsonObject { ["id"] = $"msg_{Interlocked.Increment(ref calls)}", ["type"] = "message", ["role"] = "assistant", ["model"] = model, ["content"] = new JsonArray(), ["stop_reason"] = null, ["usage"] = new JsonObject { ["input_tokens"] = 10, ["output_tokens"] = 1 } } }),
            .. written,
            ("message_delta", new JsonObject { ["type"] = "message_delta", ["delta"] = new JsonObject { ["stop_reason"] = turn.Tool is null ? "end_turn" : "tool_use" }, ["usage"] = new JsonObject { ["output_tokens"] = 5 } }),
            ("message_stop", new JsonObject { ["type"] = "message_stop" })]);
    }

    private async Task Responses(HttpListenerContext context, JsonElement body)
    {
        List<Item> items = [];
        List<string> tools = [];
        Dictionary<string, (string Name, string Space)> spaces = [];

        // Newer versions give the tools as an item of the input, older ones beside it.
        IEnumerable<JsonElement> given = body.GetProperty("input").EnumerateArray()
            .Where(item => item.TryGetProperty("type", out JsonElement type) && type.GetString() == "additional_tools")
            .SelectMany(item => item.GetProperty("tools").EnumerateArray());

        if (body.TryGetProperty("tools", out JsonElement listed))
        {
            given = given.Concat(listed.EnumerateArray());
        }

        foreach (JsonElement tool in given)
        {
            string name = tool.TryGetProperty("name", out JsonElement named) ? named.GetString()! : tool.GetProperty("type").GetString()!;

            if (tool.GetProperty("type").GetString() == "namespace")
            {
                foreach (JsonElement inner in tool.GetProperty("tools").EnumerateArray())
                {
                    string bare = inner.GetProperty("name").GetString()!;
                    string full = name == "functions" ? bare : $"{name.TrimEnd('_')}__{bare}";
                    spaces[full] = (bare, name);
                    tools.Add(full);
                }
            }
            else
            {
                tools.Add(name);
            }
        }

        foreach (JsonElement item in body.GetProperty("input").EnumerateArray())
        {
            string? kind = item.TryGetProperty("type", out JsonElement type) ? type.GetString() : "message";

            if (kind == "function_call_output")
            {
                items.Add(new Item(false, true, item.GetRawText()));
            }
            else if (kind == "message" && item.GetProperty("role").GetString() == "user")
            {
                items.AddRange(item.GetProperty("content").EnumerateArray().Where(part => part.TryGetProperty("text", out _)).Select(part => new Item(true, false, part.GetProperty("text").GetString()!)));
            }
        }

        Turn turn = Decide(items, tools);

        if (turn.Failure is { } failure)
        {
            // OpenAI reports a full context window and a failure while answering in the stream, not with the status.
            if (failure.Code is "context_length_exceeded" or "server_error")
            {
                await Events(context, ("response.failed", new JsonObject { ["type"] = "response.failed", ["response"] = new JsonObject { ["id"] = "resp_failed", ["error"] = new JsonObject { ["code"] = failure.Code, ["message"] = failure.Message } } }));
                return;
            }

            await Refuse(context, failure);
            return;
        }

        int number = Interlocked.Increment(ref calls);
        JsonObject output;

        // Codex asks for a compaction with an item of its own, and takes exactly one back.
        if (body.GetProperty("input").EnumerateArray().Any(item => item.TryGetProperty("type", out JsonElement type) && type.GetString() == "compaction_trigger"))
        {
            output = new JsonObject { ["type"] = "compaction", ["id"] = $"cmp_{number}", ["encrypted_content"] = "summary" };
        }
        else if (turn.Tool is null)
        {
            output = new JsonObject { ["type"] = "message", ["role"] = "assistant", ["id"] = $"msg_{number}", ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = turn.Text }) };
        }
        else
        {
            output = new JsonObject { ["type"] = "function_call", ["id"] = $"fc_{number}", ["call_id"] = $"call_{number}", ["name"] = turn.Tool, ["arguments"] = turn.Text };

            if (spaces.TryGetValue(turn.Tool, out (string Name, string Space) spaced))
            {
                output["name"] = spaced.Name;
                output["namespace"] = spaced.Space;
            }
        }

        await Events(context,
            ("response.created", new JsonObject { ["type"] = "response.created", ["response"] = new JsonObject { ["id"] = $"resp_{number}" } }),
            ("response.output_item.done", new JsonObject { ["type"] = "response.output_item.done", ["output_index"] = 0, ["item"] = output }),
            ("response.completed", new JsonObject { ["type"] = "response.completed", ["response"] = new JsonObject { ["id"] = $"resp_{number}", ["usage"] = new JsonObject { ["input_tokens"] = 10, ["output_tokens"] = 5, ["total_tokens"] = 15 } } }));
    }

    private async Task Completions(HttpListenerContext context, JsonElement body)
    {
        List<Item> items = [];
        List<string> tools = body.TryGetProperty("tools", out JsonElement listed) ? [.. listed.EnumerateArray().Select(tool => tool.GetProperty("function").GetProperty("name").GetString()!)] : [];

        foreach (JsonElement message in body.GetProperty("messages").EnumerateArray())
        {
            string? role = message.GetProperty("role").GetString();

            if (role == "tool")
            {
                items.Add(new Item(false, true, message.GetRawText()));
            }
            else if (role == "user")
            {
                JsonElement content = message.GetProperty("content");
                items.AddRange(content.ValueKind == JsonValueKind.String ? [new Item(true, false, content.GetString()!)] : content.EnumerateArray().Where(part => part.TryGetProperty("text", out _)).Select(part => new Item(true, false, part.GetProperty("text").GetString()!)));
            }
        }

        Turn turn = Decide(items, tools, true);

        if (turn.Failure is { } failure)
        {
            await Refuse(context, failure);
            return;
        }

        JsonObject delta = turn.Tool is null
            ? new JsonObject { ["role"] = "assistant", ["content"] = turn.Text }
            : new JsonObject { ["role"] = "assistant", ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = 0, ["id"] = $"call_{Interlocked.Increment(ref calls)}", ["type"] = "function", ["function"] = new JsonObject { ["name"] = turn.Tool, ["arguments"] = turn.Text } }) };

        JsonObject Chunk(JsonObject change, string? finish)
            => new() { ["id"] = "chatcmpl", ["object"] = "chat.completion.chunk", ["created"] = 0, ["model"] = "fake-model", ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = change, ["finish_reason"] = finish }) };

        JsonObject last = Chunk([], turn.Tool is null ? "stop" : "tool_calls");
        last["usage"] = new JsonObject { ["prompt_tokens"] = 10, ["completion_tokens"] = 5, ["total_tokens"] = 15 };
        await Events(context, (null, Chunk(delta, null)), (null, last), (null, null));
    }

    // OpenAI says that it is overloaded with another status than Anthropic.
    private Task Refuse(HttpListenerContext context, Refusal failure)
    {
        context.Response.Headers["retry-after"] = "0";
        return Json(context, failure.Status == 529 ? 503 : failure.Status, new JsonObject { ["error"] = new JsonObject { ["type"] = failure.Kind, ["code"] = failure.Code, ["message"] = failure.Message } }.ToJsonString());
    }

    private Refusal? Refused(string marker)
        => marker.Split('-') is [_, string kind, _] ? kind switch
        {
            "fail" => new(400, "invalid_request_error", "invalid_request_error", null, "the model failed"),
            "auth" => new(401, "authentication_error", "invalid_request_error", "invalid_api_key", "invalid api key"),
            "rate" => new(429, "rate_limit_error", "requests", "rate_limit_exceeded", "too many requests"),
            "quota" => new(429, "rate_limit_error", "usage_limit_reached", "usage_limit_reached", "the usage limit has been reached"),
            "busy" => new(529, "overloaded_error", "server_error", "server_is_overloaded", "overloaded"),
            "flaky" => new(529, "overloaded_error", "server_error", "server_error", "overloaded"),
            "full" => new(400, "invalid_request_error", "invalid_request_error", "context_length_exceeded", "prompt is too long: 250000 tokens > 200000 maximum"),
            _ => null
        } : null;

    // The tools put the name of the server before that of a tool, each in its own way.
    private bool Names(string tool, string name)
        => tool.EndsWith($"_{name}", StringComparison.Ordinal) || tool.EndsWith($"-{name}", StringComparison.Ordinal);

    private Turn Decide(IReadOnlyList<Item> items, IReadOnlyList<string> tools, bool retriesForever = false)
    {
        string? gateTool = tools.FirstOrDefault(tool => Names(tool, "gate"));

        if (IsBroken)
        {
            return new Turn(null, string.Empty, Refused("mk-fail-now"));
        }

        // OpenCode takes a summary only in the shape it asks for.
        if (items.LastOrDefault(item => item.User) is { } asked && asked.Text.Contains("## Objective", StringComparison.Ordinal))
        {
            return new Turn(null, "## Objective\n- Say a word.\n\n## Requirements\n- (none)\n\n## Decisions\n- (none)\n\n## Work State\n### Completed\n- The word was said.\n\n### Active\n- (none)\n\n### Blocked\n- (none)\n\n## Next Move\n1. (none)\n\n## Relevant Files\n(none)\n\n## Important Context\n- (none)");
        }

        // Requests without the session's tools are the tool's own, such as one for a title.
        if (gateTool is null)
        {
            return new Turn(null, "ok");
        }

        List<(int At, string Marker)> inputs = [.. items.Index().SelectMany(entry => entry.Item.User || entry.Item.Result ? marker.Matches(entry.Item.Text).Select(match => (entry.Index, match.Value)) : [])];
        (int at, string newest) = inputs.Count > 0 ? inputs[^1] : (-1, string.Empty);
        bool answered = items.Skip(at + 1).Any(item => item.Result);

        lock (gate)
        {
            seen = [.. inputs.Select(input => input.Marker).Distinct()];
            offered = tools;

            foreach (Item item in items.Where(item => item.Result && item.Text.Length > longestResult.Length))
            {
                longestResult = item.Text;
            }
        }

        // A flaky model refuses once. A tool that would retry for ever gets through after two refusals of the passing kinds.
        int passes = newest.StartsWith("mk-flaky-", StringComparison.Ordinal) ? 1 : retriesForever && (newest.StartsWith("mk-rate-", StringComparison.Ordinal) || newest.StartsWith("mk-busy-", StringComparison.Ordinal)) ? 2 : int.MaxValue;

        if (Refused(newest) is { } refusal && Refusals(newest) < passes)
        {
            return new Turn(null, string.Empty, refusal);
        }

        if (newest.StartsWith("mk-tool-", StringComparison.Ordinal) && !answered)
        {
            return new Turn(tools.First(tool => Names(tool, "echo")), "{}");
        }

        if (newest.StartsWith("mk-hold-", StringComparison.Ordinal) && !answered)
        {
            return new Turn(gateTool, "{}");
        }

        if (newest.StartsWith("mk-bulk-", StringComparison.Ordinal) && !answered)
        {
            return new Turn(tools.First(tool => Names(tool, "bulk")), "{}");
        }

        if (newest.StartsWith("mk-find-", StringComparison.Ordinal) && !answered)
        {
            return new Turn(tools.First(tool => Names(tool, "search_web")), $"{{\"query\":\"{newest}\",\"max_results\":3}}");
        }

        if (newest.StartsWith("mk-asks-", StringComparison.Ordinal) && !answered)
        {
            return new Turn(tools.First(tool => Names(tool, "ask_user")), $"{{\"question\":\"{newest}\",\"options\":[{{\"label\":\"Red\",\"description\":\"warm\"}},{{\"label\":\"Blue\"}}]}}");
        }

        // A note to the user is a second thinking block before a tool call, which only Anthropic's models write.
        if (newest.StartsWith("mk-note-", StringComparison.Ordinal) && !answered)
        {
            return new Turn(gateTool, "{}", Thoughts: ["why", $"note:{newest}"]);
        }

        if (newest.StartsWith("mk-mend-", StringComparison.Ordinal) || newest.StartsWith("mk-wrong-", StringComparison.Ordinal))
        {
            int correction = items.Index().LastOrDefault(entry => entry.Item.User && entry.Item.Text.Contains("Your answer does not follow", StringComparison.Ordinal), (-1, null!)).Index;
            string given = correction > at && newest.StartsWith("mk-mend-", StringComparison.Ordinal) ? """{"word":"mended"}""" : """{"word":1}""";

            if (tools.Contains("StructuredOutput"))
            {
                return items.Skip(Math.Max(at, correction) + 1).Any(item => item.Result) ? new Turn(null, "done") : new Turn("StructuredOutput", given);
            }

            return new Turn(null, given);
        }

        if (newest.StartsWith("mk-json-", StringComparison.Ordinal))
        {
            string word = $"{{\"word\":\"{newest}\"}}";

            if (tools.Contains("StructuredOutput"))
            {
                return answered ? new Turn(null, "done") : new Turn("StructuredOutput", word);
            }

            return new Turn(null, word);
        }

        return new Turn(null, $"re:{newest}");
    }

    // How often the marker was refused before, and counts this time.
    private int Refusals(string marker)
    {
        lock (gate)
        {
            int before = refusals.GetValueOrDefault(marker);
            refusals[marker] = before + 1;
            return before;
        }
    }

    private async Task Json(HttpListenerContext context, int status, string body)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
        context.Response.Close();
    }

    private async Task Events(HttpListenerContext context, params (string? Name, JsonObject? Data)[] events)
    {
        context.Response.ContentType = "text/event-stream";
        context.Response.SendChunked = true;
        string body = string.Concat(events.Select(entry => $"{(entry.Name is null ? string.Empty : $"event: {entry.Name}\n")}data: {entry.Data?.ToJsonString() ?? "[DONE]"}\n\n"));
        await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
        context.Response.Close();
    }

    private sealed record Item(bool User, bool Result, string Text);

    private sealed record Turn(string? Tool, string Text, Refusal? Failure = null, IReadOnlyList<string>? Thoughts = null);

    private sealed record Refusal(int Status, string Anthropic, string Kind, string? Code, string Message);
}
