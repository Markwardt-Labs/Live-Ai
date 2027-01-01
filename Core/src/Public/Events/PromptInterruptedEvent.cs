namespace Markwardt.LiveAi;

/// <summary>
/// The prompt was interrupted with <see cref="IPromptSession.Interrupt" />, so the AI stopped before it was done. It is the last event of the prompt. The request that asked it fails as <see cref="PromptFailureKind.Interrupted" />, with what the AI had written until then, and no <see cref="PromptFailureEvent" /> is reported.
/// </summary>
public sealed record PromptInterruptedEvent : PromptEvent;
