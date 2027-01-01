namespace Markwardt.LiveAi;

/// <summary>
/// A prompt started on another model, or with other settings, than the one before it. It is only reported on <see cref="IPromptSession" />. Another model that answers in place of the chosen one is a <see cref="PromptModelChangedEvent" />.
/// </summary>
public sealed record PromptModelEvent : PromptEvent
{
    /// <summary>
    /// Gets what the session runs on now, as <see cref="IPromptSession.Model" /> reads it.
    /// </summary>
    public required PromptRunning Running { get; init; }
}
