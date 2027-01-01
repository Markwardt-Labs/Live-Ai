namespace Markwardt.LiveAi;

/// <summary>
/// The JSON-RPC conversation with a <c>copilot --headless --stdio</c> process, whose messages each follow a <c>Content-Length</c> header.
/// </summary>
internal interface ICopilotConnection
{
    /// <summary>
    /// Gets a value indicating whether the process has closed its output, so that nothing more comes.
    /// </summary>
    bool IsClosed { get; }

    /// <summary>
    /// Sends a request and waits for its answer.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <param name="parameters">The parameters.</param>
    /// <param name="answered">Sees the result before any message that follows it is read, or <see langword="null" />.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The result.</returns>
    /// <exception cref="PromptException">The request was refused, or the process stopped.</exception>
    Task<JsonElement> Request(string method, JsonObject parameters, Action<JsonElement>? answered = null, CancellationToken cancellation = default);

    /// <summary>
    /// Gets the next notification of the process.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The notification, or <see langword="null" /> once the process has closed its output.</returns>
    Task<JsonElement?> Next(CancellationToken cancellation = default);

    /// <summary>
    /// Takes the notifications that wait to be read.
    /// </summary>
    /// <returns>The notifications.</returns>
    IReadOnlyList<JsonElement> Drain();
}

/// <inheritdoc />
internal sealed class CopilotConnection : ICopilotConnection
{
    /// <summary>
    /// Starts reading what the process writes.
    /// </summary>
    /// <param name="input">What the process reads.</param>
    /// <param name="output">What the process writes.</param>
    /// <param name="trace">Sees the messages, or <see langword="null" />.</param>
    public CopilotConnection(Stream input, Stream output, IPromptTrace? trace = null)
    {
        this.input = input;
        this.trace = trace;
        _ = Task.Run(() => Pump(output));
    }

    private readonly Stream input;

    private readonly IPromptTrace? trace;

    private readonly Channel<JsonElement> notifications = Channel.CreateUnbounded<JsonElement>(new UnboundedChannelOptions { SingleReader = true });

    private readonly ConcurrentDictionary<int, Pending> pending = new();

    private readonly SemaphoreSlim writing = new(1, 1);

    private int requests;

    private volatile bool closed;

    /// <inheritdoc />
    public bool IsClosed => closed;

    /// <inheritdoc />
    public async Task<JsonElement> Request(string method, JsonObject parameters, Action<JsonElement>? answered = null, CancellationToken cancellation = default)
    {
        int id = Interlocked.Increment(ref requests);
        Pending waiting = new(new(TaskCreationOptions.RunContinuationsAsynchronously), answered);
        pending[id] = waiting;

        try
        {
            if (closed)
            {
                throw new PromptException("Copilot stopped.");
            }

            await Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters }.ToJsonString(), cancellation);
            return await waiting.Answer.Task.WaitAsync(cancellation);
        }
        finally
        {
            pending.TryRemove(id, out _);
        }
    }

    /// <inheritdoc />
    public async Task<JsonElement?> Next(CancellationToken cancellation = default)
    {
        while (await notifications.Reader.WaitToReadAsync(cancellation))
        {
            if (notifications.Reader.TryRead(out JsonElement message))
            {
                return message;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public IReadOnlyList<JsonElement> Drain()
    {
        List<JsonElement> waiting = [];

        while (notifications.Reader.TryRead(out JsonElement message))
        {
            waiting.Add(message);
        }

        return waiting;
    }

    private async Task Write(string message, CancellationToken cancellation = default)
    {
        byte[] body = Encoding.UTF8.GetBytes(message);
        await writing.WaitAsync(cancellation);

        try
        {
            trace?.Sent(message);
            await input.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"), CancellationToken.None);
            await input.WriteAsync(body, CancellationToken.None);
            await input.FlushAsync(cancellation);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
        finally
        {
            writing.Release();
        }
    }

    private async Task Pump(Stream output)
    {
        try
        {
            BufferedStream reader = new(output, 64 * 1024);

            while (await ReadMessage(reader) is { } body)
            {
                trace?.Received(body);
                await Take(body);
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException or FormatException or OverflowException)
        {
        }
        finally
        {
            closed = true;
            notifications.Writer.TryComplete();

            foreach (Pending waiting in pending.Values)
            {
                waiting.Answer.TrySetException(new PromptException("Copilot stopped."));
            }
        }
    }

    private async Task Take(string body)
    {
        JsonElement message;

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            message = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return;
        }

        if (message.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (message.TryGetProperty("method", out _))
        {
            if (message.TryGetProperty("id", out JsonElement asked))
            {
                await Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = JsonNode.Parse(asked.GetRawText()), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "The library does not answer requests of the tool." } }.ToJsonString());
            }
            else
            {
                notifications.Writer.TryWrite(message);
            }
        }
        else if (message.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int number) && pending.TryGetValue(number, out Pending? waiting))
        {
            if (message.TryGetProperty("error", out JsonElement error))
            {
                waiting.Answer.TrySetException(new PromptException(error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out JsonElement text) && text.GetString() is { Length: > 0 } reason ? reason : "Copilot refused a request."));
            }
            else
            {
                JsonElement result = message.TryGetProperty("result", out JsonElement found) ? found : default;
                waiting.Answered?.Invoke(result);
                waiting.Answer.TrySetResult(result);
            }
        }
    }

    private async Task<string?> ReadMessage(Stream reader)
    {
        int length = -1;
        StringBuilder header = new();
        byte[] one = new byte[1];

        while (true)
        {
            if (await reader.ReadAsync(one) == 0)
            {
                return null;
            }

            if (one[0] != (byte)'\n')
            {
                header.Append((char)one[0]);
                continue;
            }

            string line = header.ToString().TrimEnd('\r');
            header.Clear();

            if (line.Length == 0)
            {
                if (length >= 0)
                {
                    break;
                }
            }
            else if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                length = int.Parse(line.AsSpan("Content-Length:".Length).Trim(), CultureInfo.InvariantCulture);
            }
        }

        byte[] body = new byte[length];
        await reader.ReadExactlyAsync(body);
        return Encoding.UTF8.GetString(body);
    }

    private sealed record Pending(TaskCompletionSource<JsonElement> Answer, Action<JsonElement>? Answered);
}
