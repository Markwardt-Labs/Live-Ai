namespace Markwardt.LiveAi.Tests;

/// <summary>
/// An MCP server over HTTP that is not the library's own, which offers one tool and keeps the headers it was sent.
/// </summary>
internal sealed class ExternalServer : IAsyncDisposable
{
    private readonly HttpListener listener;

    private readonly Task serving;

    private readonly ConcurrentQueue<IReadOnlyDictionary<string, string>> requests = [];

    public ExternalServer()
    {
        (listener, string url) = LocalListener.Start();
        Url = $"{url}/mcp";
        serving = Task.Run(Serve);
    }

    public string Url { get; }

    /// <summary>
    /// Gets the headers of the requests so far, by their names in any case.
    /// </summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> Requests => [.. requests];

    public async ValueTask DisposeAsync()
    {
        listener.Close();
        await serving;
    }

    private async Task Serve()
    {
        while (true)
        {
            try
            {
                await Answer(await listener.GetContextAsync());
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                if (!listener.IsListening)
                {
                    return;
                }
            }
        }
    }

    private async Task Answer(HttpListenerContext context)
    {
        HttpListenerRequest request = context.Request;
        requests.Enqueue(request.Headers.AllKeys.OfType<string>().ToDictionary(name => name, name => request.Headers[name]!, StringComparer.OrdinalIgnoreCase));
        JsonObject? asked = request.HttpMethod == "POST" ? JsonNode.Parse(await new StreamReader(request.InputStream, Encoding.UTF8).ReadToEndAsync()) as JsonObject : null;

        JsonObject? result = asked?["method"]?.GetValue<string>() switch
        {
            "initialize" => new JsonObject { ["protocolVersion"] = asked["params"]!["protocolVersion"]!.DeepClone(), ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() }, ["serverInfo"] = new JsonObject { ["name"] = "external", ["version"] = "1" } },
            "tools/list" => new JsonObject { ["tools"] = new JsonArray(new JsonObject { ["name"] = "other", ["description"] = "Does nothing.", ["inputSchema"] = new JsonObject { ["type"] = "object" } }) },
            _ => asked?["id"] is null ? null : new JsonObject()
        };

        context.Response.StatusCode = asked is null ? 405 : result is null ? 202 : 200;

        if (result is not null)
        {
            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = asked!["id"]!.DeepClone(), ["result"] = result }.ToJsonString()));
        }

        context.Response.Close();
    }
}
