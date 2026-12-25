namespace Markwardt.LiveAi.Testing;

/// <summary>
/// A prompt that a <see cref="FakePromptSession" /> was given, as the real session would have run it.
/// </summary>
public sealed record FakePrompt
{
    private readonly List<string> steering = [];

    private readonly List<string> steeringNotes = [];

    /// <summary>
    /// Gets when the prompt started.
    /// </summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>
    /// Gets the prompt text, with the paragraphs added to the request joined.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets the input the session was given with <see cref="IPromptSession.Send(object, PromptSendOptions?, CancellationToken)" /> or a mixed request while the prompt ran, which the AI took into its work at once.
    /// </summary>
    public IReadOnlyList<string> Steered
    {
        get
        {
            lock (steering)
            {
                return [.. steering];
            }
        }
    }

    /// <summary>
    /// Gets the notes that came with the input in <see cref="Steered" />.
    /// </summary>
    public IReadOnlyList<string> SteeredNotes
    {
        get
        {
            lock (steering)
            {
                return [.. steeringNotes];
            }
        }
    }

    /// <summary>
    /// Gets the files of the prompt, read when it was asked.
    /// </summary>
    public IReadOnlyList<PromptAttachment> Attachments { get; init; } = [];

    /// <summary>
    /// Gets the schema the answer had to follow, or <see langword="null" /> for plain text.
    /// </summary>
    public JsonElement? Schema { get; init; }

    /// <summary>
    /// Gets how capable the model was that the prompt ran with: the session's at the time.
    /// </summary>
    public PromptCapability Capability { get; init; } = PromptCapability.Balanced;

    /// <summary>
    /// Gets how much effort the model put into the prompt: the session's at the time.
    /// </summary>
    public PromptEffort Effort { get; init; } = PromptEffort.High;

    /// <summary>
    /// Gets the model the session asked for by name when the prompt was asked, or <see langword="null" />.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// Gets the version of the model the session asked for, or <see langword="null" /> for the latest.
    /// </summary>
    public string? ModelVersion { get; init; }

    /// <summary>
    /// Gets the effort level the session asked for by name, or <see langword="null" />.
    /// </summary>
    public string? EffortLevel { get; init; }

    /// <summary>
    /// Gets the notes the session was told (with <see cref="IPromptSession.Send(object, PromptSendOptions?, CancellationToken)" />) since the prompt before this one, which are delivered with it.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    internal void Take(string text, IReadOnlyList<string> told)
    {
        lock (steering)
        {
            steering.Add(text);

            steeringNotes.AddRange(told);
        }
    }
}
