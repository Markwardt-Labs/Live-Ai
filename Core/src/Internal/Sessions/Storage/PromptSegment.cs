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
    /// Gets the setup the segment ran with, which holds what its provider needs of it, the API key too.
    /// </summary>
    public PromptSetup? Setup { get; init; }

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

/// <summary>
/// A list that cannot change and equals another with the same items in the same order, so that what is stored can be compared.
/// </summary>
/// <param name="items">The items, which are copied.</param>
internal sealed class PromptStoredList<T>(IEnumerable<T> items) : ReadOnlyCollection<T>([.. items])
{
    /// <inheritdoc />
    public override bool Equals(object? obj)
        => obj is PromptStoredList<T> other && this.SequenceEqual(other);

    /// <inheritdoc />
    public override int GetHashCode()
        => Count;
}
