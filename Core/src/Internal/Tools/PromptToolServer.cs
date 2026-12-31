namespace Markwardt.LiveAi;

/// <summary>
/// A running local MCP server that offers a set of <see cref="PromptTool" />s to the AI's tool.
/// </summary>
internal interface IPromptToolServer : IAsyncDisposable
{
    /// <summary>
    /// Gets how the tool reaches the server.
    /// </summary>
    ToolEndpoint Endpoint { get; }

    /// <summary>
    /// Cancels every call that runs, and every call made from now until <see cref="Finish" />.
    /// </summary>
    void Interrupt();

    /// <summary>
    /// Cancels every call that runs, as the prompt they belong to has ended, and takes calls of the next one.
    /// </summary>
    /// <returns>A task that completes once the tools have stopped, or after a few seconds for one that does not heed the cancellation.</returns>
    Task Finish();
}

/// <inheritdoc />
/// <param name="tools">The tools to offer.</param>
/// <param name="listener">The started listener to serve on.</param>
/// <param name="endpoint">How the tool reaches the listener.</param>
internal sealed class PromptToolServer(IReadOnlyList<PromptTool> tools, HttpListener listener, ToolEndpoint endpoint) : IPromptToolServer
{
    private readonly CancellationTokenSource stopping = new();

    private readonly JsonElement noArguments = JsonDocument.Parse("{}").RootElement;

    private Task serving = Task.CompletedTask;

    private readonly TimeSpan stopGrace = TimeSpan.FromSeconds(5);

    private readonly object calling = new();

    private readonly Dictionary<CancellationTokenSource, string> calls = [];

    private readonly HashSet<Task> running = [];

    private readonly ResultLimit results = new();

    private bool interrupted;

    private int disposed;

    /// <inheritdoc />
    public ToolEndpoint Endpoint { get; } = endpoint;

    /// <summary>
    /// Starts answering requests.
    /// </summary>
    public void Start()
        => serving = Task.Run(Serve, CancellationToken.None);

    /// <inheritdoc />
    public void Interrupt()
        => Cancel(null, true);

    /// <inheritdoc />
    public async Task Finish()
    {
        Cancel(null, true);
        Task[] stopping;

        lock (calling)
        {
            stopping = [.. running];
        }

        await Task.WhenAny(Task.WhenAll(stopping), Task.Delay(stopGrace));

        lock (calling)
        {
            interrupted = false;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 1)
        {
            return;
        }

        await stopping.CancelAsync();
        listener.Close();
        await serving;
        stopping.Dispose();
    }

    private void Cancel(string? id, bool all)
    {
        List<CancellationTokenSource> cancelled;

        lock (calling)
        {
            interrupted |= all;
            cancelled = [.. calls.Where(call => all || call.Value == id).Select(call => call.Key)];
        }

        foreach (CancellationTokenSource call in cancelled)
        {
            try
            {
                call.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private async Task Serve()
    {
        List<Task> handling = [];

        while (!stopping.IsCancellationRequested)
        {
            HttpListenerContext context;

            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                break;
            }

            handling.RemoveAll(task => task.IsCompleted);
            handling.Add(Handle(context));
        }

        await Task.WhenAll(handling);
    }

    private async Task Handle(HttpListenerContext context)
    {
        try
        {
            if (!Authorized(context.Request))
            {
                Reply(context, 401);
            }
            else if (context.Request.HttpMethod != "POST")
            {
                context.Response.AddHeader("Allow", "POST");
                Reply(context, 405);
            }
            else
            {
                await Answer(context);
            }
        }
        catch (Exception)
        {
            context.Response.Abort();
        }
    }

    private async Task Answer(HttpListenerContext context)
    {
        JsonDocument document;

        try
        {
            document = await JsonDocument.ParseAsync(context.Request.InputStream, cancellationToken: stopping.Token);
        }
        catch (JsonException)
        {
            await Respond(context, Failure(null, -32700, "Parse error"));
            return;
        }

        using (document)
        {
            JsonElement request = document.RootElement;

            if (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("method", out JsonElement method) || method.ValueKind != JsonValueKind.String || method.GetString() is not { } name)
            {
                await Respond(context, Failure(null, -32600, "Invalid request"));
            }
            else if (!request.TryGetProperty("id", out JsonElement id))
            {
                if (name == "notifications/cancelled" && request.TryGetProperty("params", out JsonElement cancelled) && cancelled.ValueKind == JsonValueKind.Object && cancelled.TryGetProperty("requestId", out JsonElement target))
                {
                    Cancel(target.GetRawText(), false);
                }

                Reply(context, 202);
            }
            else
            {
                JsonElement parameters = request.TryGetProperty("params", out JsonElement found) ? found : noArguments;
                JsonNode? identifier = JsonNode.Parse(id.GetRawText());
                await Respond(context, await Dispatch(name, parameters, identifier, id.GetRawText()));
            }
        }
    }

    private async Task<JsonObject> Dispatch(string method, JsonElement parameters, JsonNode? id, string request)
    {
        switch (method)
        {
            case "initialize":
                string version = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("protocolVersion", out JsonElement requested) && requested.GetString() is { Length: > 0 } text ? text : "2025-06-18";
                return Success(id, new JsonObject
                {
                    ["protocolVersion"] = version,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "Markwardt.LiveAi", ["version"] = "1" }
                });
            case "ping":
                return Success(id, new JsonObject());
            case "tools/list":
                return Success(id, new JsonObject { ["tools"] = new JsonArray(tools.Select(Describe).ToArray()) });
            case "tools/call":
                return await Call(parameters, id, request);
            default:
                return Failure(id, -32601, $"Method not found: {method}");
        }
    }

    private async Task<JsonObject> Call(JsonElement parameters, JsonNode? id, string request)
    {
        string? name = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("name", out JsonElement found) ? found.GetString() : null;

        if (tools.FirstOrDefault(candidate => candidate.Name == name) is not { } tool)
        {
            return Failure(id, -32602, $"Unknown tool: {name}");
        }

        // Cloned, since a call that is cancelled is answered while its tool may still be reading them.
        JsonElement arguments = parameters.TryGetProperty("arguments", out JsonElement given) && given.ValueKind == JsonValueKind.Object ? given.Clone() : noArguments;

        string output;
        bool failed;
        using CancellationTokenSource call = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
        CancellationToken token = call.Token;
        Task<string>? work = null;

        lock (calling)
        {
            calls[call] = request;

            if (interrupted)
            {
                call.Cancel();
            }
            else
            {
                work = Task.Run(() => tool.Handler(arguments, token), CancellationToken.None);
                running.Add(work);
            }
        }

        if (work is not null)
        {
            _ = work.ContinueWith(Ran, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        try
        {
            output = work is null ? throw new OperationCanceledException(token) : await work.WaitAsync(token);
            failed = false;
        }
        catch (Exception exception)
        {
            output = token.IsCancellationRequested ? "The call was cancelled." : exception.Message;
            failed = true;
        }
        finally
        {
            lock (calling)
            {
                calls.Remove(call);
            }
        }

        return Success(id, Content(output, failed));
    }

    private void Ran(Task work)
    {
        // Read, so that a failure of a call nobody waits for any more is not reported as unobserved.
        _ = work.Exception;

        lock (calling)
        {
            running.Remove(work);
        }
    }

    private JsonNode Describe(PromptTool tool)
        => new JsonObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["inputSchema"] = JsonNode.Parse(tool.InputSchema.GetRawText()),
            // Claude Code cuts long results short of the library's limit unless a tool says it gives longer ones.
            ["_meta"] = new JsonObject { ["anthropic/maxResultSizeChars"] = results.ToolCharacters }
        };

    private JsonObject Content(string text, bool isError)
        => new()
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = results.Cut(text) }),
            ["isError"] = isError
        };

    private JsonObject Success(JsonNode? id, JsonObject result)
        => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    private JsonObject Failure(JsonNode? id, int code, string message)
        => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    private bool Authorized(HttpListenerRequest request)
        => request.Headers["Authorization"] is { } header && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header), Encoding.UTF8.GetBytes($"Bearer {Endpoint.Token}"));

    private void Reply(HttpListenerContext context, int status)
    {
        context.Response.StatusCode = status;
        context.Response.Close();
    }

    private async Task Respond(HttpListenerContext context, JsonObject body)
    {
        ReadOnlyMemory<byte> bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        context.Response.StatusCode = 200;
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes, stopping.Token);
        context.Response.Close();
    }
}
