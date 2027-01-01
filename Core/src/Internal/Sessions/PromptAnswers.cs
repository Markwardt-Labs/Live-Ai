namespace Markwardt.LiveAi;

/// <summary>
/// The requests that were mixed into the work of the AI and wait for it to answer them with a tool.
/// </summary>
internal interface IPromptAnswers
{
    /// <summary>
    /// Gets the tool the AI answers with.
    /// </summary>
    PromptTool Tool { get; }

    /// <summary>
    /// Adds a request.
    /// </summary>
    /// <param name="text">What is asked.</param>
    /// <param name="schema">The schema the answer must follow, or <see langword="null" /> for text.</param>
    /// <returns>The request, which waits until it is answered, failed or forgotten.</returns>
    PromptPendingAnswer Ask(string text, JsonElement? schema);

    /// <summary>
    /// Tells whether a request still waits.
    /// </summary>
    /// <param name="id">The identifier of the request.</param>
    /// <returns>Whether someone waits for the answer.</returns>
    bool IsWaiting(string id);

    /// <summary>
    /// Fails a request that has no answer yet.
    /// </summary>
    /// <param name="id">The identifier of the request.</param>
    /// <param name="failure">What it fails with.</param>
    void Fail(string id, Exception failure);

    /// <summary>
    /// Fails every request that has no answer yet.
    /// </summary>
    /// <param name="failure">What they fail with.</param>
    void FailAll(Exception failure);

    /// <summary>
    /// Forgets a request nobody waits for any more.
    /// </summary>
    /// <param name="id">The identifier of the request.</param>
    void Forget(string id);
}

/// <inheritdoc />
internal sealed class PromptAnswers : IPromptAnswers
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptAnswers" /> class.
    /// </summary>
    public PromptAnswers()
        => Tool = PromptTool.Library(ToolJson.Default.RespondInput, LibraryToolNames.Respond, "Answers a request that came with an identifier. Give the identifier as request_id and the answer, which is an object when the request says it follows a schema. The answer is recorded and you carry on with your work.", (input, _) => Task.FromResult(Answer(input)));

    private readonly ConcurrentDictionary<string, Pending> pending = new();

    private readonly IPromptSchema schemas = new PromptSchema();

    /// <inheritdoc />
    public PromptTool Tool { get; }

    /// <inheritdoc />
    public PromptPendingAnswer Ask(string text, JsonElement? schema)
    {
        string id = $"r{Guid.NewGuid():N}"[..13];
        Pending waiting = new(schema);
        pending[id] = waiting;
        string shape = schema is { } given ? $" as an object that follows this JSON Schema: {given.GetRawText()}" : " as text";
        return new PromptPendingAnswer(id, $"Request {id}: {text}\n\nAnswer this request by calling the {Tool.Name} tool with request_id \"{id}\" and your answer{shape}. Carry on with the rest of your work: the answer goes through the tool and not through your message.", waiting.Completion.Task);
    }

    /// <inheritdoc />
    public bool IsWaiting(string id)
        => pending.ContainsKey(id);

    /// <inheritdoc />
    public void Fail(string id, Exception failure)
    {
        if (pending.TryGetValue(id, out Pending? waiting))
        {
            waiting.Completion.TrySetException(failure);
        }
    }

    /// <inheritdoc />
    public void FailAll(Exception failure)
    {
        foreach (string id in pending.Keys)
        {
            Fail(id, failure);
        }
    }

    /// <inheritdoc />
    public void Forget(string id)
        => pending.TryRemove(id, out _);

    // What is thrown is told to the AI, so that it can answer again.
    private string Answer(RespondInput input)
    {
        if (!pending.TryGetValue(input.RequestId, out Pending? waiting))
        {
            throw new ArgumentException($"No request with the identifier '{input.RequestId}' is waiting for an answer.");
        }

        if (waiting.Schema is not { } schema)
        {
            waiting.Completion.TrySetResult(input.Answer.ValueKind == JsonValueKind.String ? input.Answer.GetString() ?? string.Empty : input.Answer.GetRawText());
            return "Recorded.";
        }

        if (input.Answer.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("The answer has to be an object that follows the schema of the request.");
        }

        (string read, string? problem) = schemas.Read(schema, input.Answer.GetRawText());

        if (problem is not null)
        {
            throw new ArgumentException($"The answer does not follow the schema of the request:\n{problem}");
        }

        waiting.Completion.TrySetResult(read);
        return "Recorded.";
    }

    /// <summary>
    /// The arguments of the tool that answers a request.
    /// </summary>
    /// <param name="RequestId">The identifier of the request.</param>
    /// <param name="Answer">The answer, as text or as what the schema of the request asks for.</param>
    internal sealed record RespondInput([property: JsonPropertyName("request_id")] string RequestId, JsonElement Answer);

    private sealed class Pending(JsonElement? schema)
    {
        public JsonElement? Schema { get; } = schema;

        public TaskCompletionSource<string> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
