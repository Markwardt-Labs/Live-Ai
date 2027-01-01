namespace Markwardt.LiveAi;

/// <summary>
/// How a question is asked with <see cref="IPrompter.Ask" />, everything optional.
/// </summary>
public sealed record PromptAskOptions
{
    /// <summary>
    /// Gets what the temporary session starts with, such as its model, its instructions and its tools, or <see langword="null" /> for the defaults.
    /// </summary>
    public PromptSessionOptions? Session { get; init; }

    /// <summary>
    /// Gets what goes along with the prompt: the attachments, the notes, the schema and the allowed values, or <see langword="null" /> for nothing. A model or effort in it goes before that of <see cref="Session" />. Its mode is not used, as the session has no other work.
    /// </summary>
    public PromptRequestOptions? Request { get; init; }
}
