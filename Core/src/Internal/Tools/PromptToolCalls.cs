namespace Markwardt.LiveAi;

/// <summary>
/// Ties the calls that reach the library's tool server to the ones the provider's tool reports, so that what a tool puts out is reported under the identifier of its call and not before it.
/// </summary>
internal interface IPromptToolCalls
{
    /// <summary>
    /// Gets or sets a value indicating whether the model the tools are offered to can be shown images.
    /// </summary>
    bool ShowsImages { get; set; }

    /// <summary>
    /// Begins a call that reached the server.
    /// </summary>
    /// <param name="id">The identifier the provider's tool sent with the call, or <see langword="null" /> when it sends none, which has the call found by its name and arguments.</param>
    /// <param name="name">The name of the tool.</param>
    /// <param name="arguments">The arguments as they were sent.</param>
    /// <returns>Takes what the tool puts out, and is disposed when the call ends.</returns>
    ILiveOutput Begin(string? id, string name, JsonElement arguments);

    /// <summary>
    /// Begins a background task.
    /// </summary>
    /// <param name="id">The identifier of the task.</param>
    /// <returns>Takes what the task puts out, and is disposed when it ends.</returns>
    ILiveOutput BeginTask(string id);

    /// <summary>
    /// Takes note of what the provider's tool reported, once the session has told of it.
    /// </summary>
    /// <param name="happened">A call or the result of one; anything else is ignored.</param>
    void Report(PromptEvent? happened);

    /// <summary>
    /// Forgets the calls of the work that is over.
    /// </summary>
    void Clear();
}

/// <inheritdoc />
/// <param name="clock">The clock the output is spaced on.</param>
/// <param name="publish">Takes each piece of output.</param>
internal sealed class PromptToolCalls(TimeProvider clock, Action<PromptToolOutputEvent> publish) : IPromptToolCalls
{
    private readonly object gate = new();

    private readonly List<Call> waiting = [];

    private readonly List<PromptToolCallEvent> reported = [];

    private volatile bool showsImages = true;

    /// <inheritdoc />
    public bool ShowsImages
    {
        get => showsImages;
        set => showsImages = value;
    }

    /// <inheritdoc />
    public ILiveOutput Begin(string? id, string name, JsonElement arguments)
    {
        Call call = new(name, arguments) { Id = id };
        call.Output = new LiveOutput(clock, text => publish(new PromptToolOutputEvent { CallId = call.Id, Text = text })) { Call = () => call.Id };

        lock (gate)
        {
            if (reported.Find(call.Is) is not { } known)
            {
                waiting.Add(call);
                return call.Output;
            }

            reported.Remove(known);
            call.Id = known.Id;
        }

        call.Output.Open();
        return call.Output;
    }

    /// <inheritdoc />
    public ILiveOutput BeginTask(string id)
    {
        LiveOutput output = new(clock, text => publish(new PromptToolOutputEvent { TaskId = id, Text = text }));
        output.Open();
        return output;
    }

    /// <inheritdoc />
    public void Report(PromptEvent? happened)
    {
        Call? found;

        lock (gate)
        {
            if (happened is PromptToolResultEvent result)
            {
                reported.RemoveAll(call => call.Id == result.Id);
            }

            if (happened is not PromptToolCallEvent { Server: "liveai" } made)
            {
                return;
            }

            found = waiting.Find(call => call.Is(made));

            if (found is null)
            {
                reported.Add(made);
                return;
            }

            waiting.Remove(found);
            found.Id = made.Id;
        }

        found.Output!.Open();
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (gate)
        {
            waiting.Clear();
            reported.Clear();
        }
    }

    private sealed class Call(string name, JsonElement arguments)
    {
        public string? Id { get; set; }

        public LiveOutput? Output { get; set; }

        public bool Is(PromptToolCallEvent made)
            => Id is { } id ? made.Id == id : made.Name == name && JsonElement.DeepEquals(made.Input, arguments);
    }
}
