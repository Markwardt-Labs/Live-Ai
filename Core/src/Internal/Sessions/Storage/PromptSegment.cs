namespace Markwardt.LiveAi;

/// <summary>
/// A part of a session that ran in one conversation of one provider. A session that was never moved has one. A conversation a session was moved back to is shared by two segments, which the handover each later one began with tells apart.
/// </summary>
internal sealed record PromptSegment
{
    /// <summary>
    /// Gets the provider whose conversation this is.
    /// </summary>
    public required PromptProvider Provider { get; init; }

    /// <summary>
    /// Gets the setup the segment ran with, as it was given, with the API key if it named one.
    /// </summary>
    public PromptSetup? Setup { get; init; }

    /// <summary>
    /// Gets what the segment ran with that came from the environment and not from <see cref="Setup" />.
    /// </summary>
    public PromptEnvironmentParts FromEnvironment { get; init; }

    /// <summary>
    /// Gets the identifier of the provider's conversation, or <see langword="null" /> when the provider has not made it.
    /// </summary>
    public string? AiSessionId { get; init; }

    /// <summary>
    /// Gets the identifier of the conversation this one branches from at its first prompt.
    /// </summary>
    public string? ForkedFrom { get; init; }

    /// <summary>
    /// Gets the message of <see cref="ForkedFrom" /> the branch continues from, or <see langword="null" /> for its end.
    /// </summary>
    public string? ForkedAt { get; init; }

    /// <summary>
    /// Gets the identifier of the handover the segment began with, or <see langword="null" /> for the first segment of the session.
    /// </summary>
    public string? Handover { get; init; }

    /// <summary>
    /// Gets how many segments from the start of the session the conversation knew when the segment began, so that the handover holds what came after them.
    /// </summary>
    public int Since { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI has been given the handover.
    /// </summary>
    public bool Received { get; init; } = true;

    /// <summary>
    /// Gets the identifier of the conversation that is read, moved and branched: the segment's own, or the one it branches from.
    /// </summary>
    [JsonIgnore]
    public string? Conversation => AiSessionId ?? ForkedFrom;
}
