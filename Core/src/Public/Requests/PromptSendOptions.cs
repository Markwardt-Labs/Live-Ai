namespace Markwardt.LiveAi;

/// <summary>
/// What goes along with an input to a session, whether it is given with <see cref="IPromptSession.Send" /> or asked with <see cref="IPromptSession.Request(string, PromptRequestOptions?, CancellationToken)" /> (whose <see cref="PromptRequestOptions" /> derive from this record and add what only a request has).
/// </summary>
public record PromptSendOptions
{
    /// <summary>
    /// Gets the files that go with the input. Images are shown to the AI, and so are PDF documents with Claude Code; text files are put into the prompt as text; anything else is refused when the input is given.
    /// </summary>
    public IReadOnlyList<PromptAttachment> Attachments { get; init; } = [];

    /// <summary>
    /// Gets what to tell the AI with the input as notes from the application and not as something the user said (that a build now passes, or that a file was changed by hand), in the order they are given. Claude Code and OpenCode are given each as a system reminder in front of the input, Codex as a developer message and Copilot as a line in front of the input. They stay in the conversation and are not stored apart from it. A note must not be blank.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// Gets the model for this prompt alone, or <see langword="null" /> for the one of the session (<see cref="IPromptSessionConfiguration.Model" />), which is not changed. Only a prompt that is work of its own can have one: every request but a <see cref="PromptRequestMode.Mixed" /> one, and input that starts work. Input given while the AI works joins that work, so there it is refused, as <see cref="PromptFailureKind.WrongState" />. Input sent while the session responds waits and is work of its own then. Another model starts without the prompt cache of the usual one.
    /// </summary>
    public PromptModelTarget? Model { get; init; }

    /// <summary>
    /// Gets the effort for this prompt alone, or <see langword="null" /> for the one of the session (<see cref="IPromptSessionConfiguration.Effort" />). It can be given where <see cref="Model" /> can.
    /// </summary>
    public PromptEffortTarget? Effort { get; init; }
}
