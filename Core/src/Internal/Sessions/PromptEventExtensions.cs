namespace Markwardt.LiveAi;

/// <summary>
/// What a session tells apart between its events.
/// </summary>
internal static class PromptEventExtensions
{
    extension(PromptEvent happened)
    {
        /// <summary>
        /// Gets a value indicating whether the event is one of those a session leaves out when <see cref="IPromptSessionTransientConfiguration.IsDetailReported" /> is off.
        /// </summary>
        public bool IsDetail => happened is PromptDeltaEvent or PromptThinkingEvent or PromptToolCallEvent or PromptToolResultEvent or PromptToolOutputEvent;
    }
}
