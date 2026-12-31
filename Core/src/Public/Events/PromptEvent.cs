namespace Markwardt.LiveAi;

/// <summary>
/// One thing that happens in a session, as reported on <see cref="IPromptSession" />: a <see cref="PromptMessageEvent" /> (and the <see cref="PromptDeltaEvent" />s that make it up), the <see cref="PromptThinkingEvent" />s of the reasoning that comes before it, a <see cref="PromptNoticeEvent" /> when the tool does something on its own, a <see cref="PromptToolCallEvent" /> and its <see cref="PromptToolResultEvent" />, a <see cref="PromptUsageEvent" />, the subscription's <see cref="PromptWindowsEvent" />, a <see cref="PromptRetryEvent" /> while the model cannot be reached, a <see cref="PromptModelChangedEvent" /> when another model answers, a <see cref="PromptInterruptedEvent" />, a <see cref="PromptTaskEvent" /> when a background task ends, a <see cref="PromptFailureEvent" />, a <see cref="PromptStateEvent" /> when the session changes state or a <see cref="PromptDescriptorsEvent" /> when what it says about itself changes.
/// </summary>
public abstract record PromptEvent;
