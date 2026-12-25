namespace Markwardt.LiveAi;

/// <summary>
/// The tool did something on its own that takes a while and shows nothing else, such as summarizing the conversation to make room in the context window, or asking the model to go on after it ran out of output tokens, or the session runs another model than before (<see cref="IsModelChange" />). It is meant to be shown to the user as a short note.
/// </summary>
public sealed record PromptNoticeEvent : PromptEvent
{
    /// <summary>
    /// Gets what the tool is doing, as a sentence.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets a value indicating whether the notice is that the session runs another model or version than it was asked for, or than it ran before (see <see cref="IPromptSessionConfiguration.Model" />), which is worth showing to the user even where the rest of what the tool does is not.
    /// </summary>
    public bool IsModelChange { get; init; }
}
