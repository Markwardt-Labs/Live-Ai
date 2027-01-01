namespace Markwardt.LiveAi;

/// <summary>
/// An <see cref="IToolDialog" /> with a tool that reads and writes a message per line.
/// </summary>
internal abstract class LineDialog : IToolDialog
{
    /// <summary>
    /// Starts reading what the tool writes.
    /// </summary>
    /// <param name="name">The name of the tool, used in messages.</param>
    /// <param name="process">The started tool, whose streams are redirected.</param>
    protected LineDialog(string name, Process process)
    {
        this.name = name;
        this.process = process;
        errors = process.StandardError.ReadTail();
        _ = Task.Run(Pump);
    }

    private readonly Process process;

    private readonly string name;

    private readonly Task<string> errors;

    private readonly Channel<JsonElement> said = Channel.CreateUnbounded<JsonElement>();

    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> pending = new(StringComparer.Ordinal);

    private readonly SemaphoreSlim writing = new(1, 1);

    private int requests;

    private int ended;

    private volatile string? stopped;

    /// <inheritdoc />
    public async Task<JsonElement> Request(string method, JsonObject? parameters = null, CancellationToken cancellation = default)
    {
        string id = Interlocked.Increment(ref requests).ToString(CultureInfo.InvariantCulture);
        TaskCompletionSource<JsonElement> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = answer;

        try
        {
            if (stopped is { } reason)
            {
                throw new PromptException(reason);
            }

            await Write(Frame(id, method, parameters ?? []), cancellation);
            return await answer.Task.WaitAsync(cancellation);
        }
        finally
        {
            pending.TryRemove(id, out _);
        }
    }

    /// <inheritdoc />
    public async Task<JsonElement?> Next(CancellationToken cancellation = default)
    {
        while (await said.Reader.WaitToReadAsync(cancellation))
        {
            if (said.Reader.TryRead(out JsonElement message))
            {
                return message;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref ended, 1) == 0)
        {
            await process.Finish();
        }
    }

    /// <summary>
    /// Writes a message that is not answered.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it is written.</returns>
    protected async Task Write(JsonObject message, CancellationToken cancellation = default)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            await process.StandardInput.WriteLineAsync(message.ToJsonString());
            await process.StandardInput.FlushAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // That it has stopped shows when it is read.
        }
        finally
        {
            writing.Release();
        }
    }

    /// <summary>
    /// Writes a request as the tool takes it.
    /// </summary>
    /// <param name="id">What the answer repeats.</param>
    /// <param name="method">What to ask.</param>
    /// <param name="parameters">What goes with it.</param>
    /// <returns>The message.</returns>
    protected abstract JsonObject Frame(string id, string method, JsonObject parameters);

    /// <summary>
    /// Reads a message as an answer.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>Which request it answers, or <see langword="null" /> for a message that is no answer, and the result or what went wrong.</returns>
    protected abstract (string? Id, JsonElement Result, string? Error) Answer(JsonElement message);

    /// <summary>
    /// Gets a text of a message.
    /// </summary>
    /// <param name="element">The object it is in.</param>
    /// <param name="property">Its name.</param>
    /// <returns>The text, or <see langword="null" />.</returns>
    protected string? Text(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task Pump()
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                Take(line);
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }

        string detail = await errors.ReadEnding();
        string reason = stopped = detail.Length > 0 ? detail : $"{name} stopped.";
        said.Writer.TryComplete();

        foreach (TaskCompletionSource<JsonElement> waiting in pending.Values)
        {
            waiting.TrySetException(new PromptException(reason));
        }
    }

    private void Take(string line)
    {
        JsonElement message;

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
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

        (string? id, JsonElement result, string? error) = Answer(message);

        if (id is null)
        {
            said.Writer.TryWrite(message);
        }
        else if (pending.TryGetValue(id, out TaskCompletionSource<JsonElement>? waiting))
        {
            _ = error is null ? waiting.TrySetResult(result) : waiting.TrySetException(new PromptException(error));
        }
    }
}
