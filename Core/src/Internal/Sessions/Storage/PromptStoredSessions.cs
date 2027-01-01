namespace Markwardt.LiveAi;

/// <summary>
/// The stored sessions that could be read.
/// </summary>
/// <param name="Links">The sessions, the most recently loaded first.</param>
/// <param name="IsComplete">Whether every stored session could be read. When not, what one of the others needs is not known.</param>
internal sealed record PromptStoredSessions(IReadOnlyList<PromptSessionLink> Links, bool IsComplete);
