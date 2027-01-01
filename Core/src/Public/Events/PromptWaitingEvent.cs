namespace Markwardt.LiveAi;

/// <summary>
/// The prompt has to wait because the local server it runs on takes no more prompts at once (<see cref="PromptEnvironment.LocalPrompts" />). It is reported before the prompt reaches the AI, and again when a prompt that gave up its place while a tool waited for other work has to wait for it. Whatever follows says that the wait is over.
/// </summary>
public sealed record PromptWaitingEvent : PromptEvent
{
    /// <summary>
    /// Gets how many other prompts that wait for the server come before this one, not counting those that run.
    /// </summary>
    public required int Ahead { get; init; }
}
