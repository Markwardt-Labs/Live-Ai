namespace Markwardt.LiveAi;

/// <summary>
/// What decides which tools a prompt is offered.
/// </summary>
internal sealed record PromptToolOffer
{
    /// <summary>
    /// Gets the settings of the session as the prompt took them.
    /// </summary>
    public required PromptSessionSettingsSnapshot Settings { get; init; }

    /// <summary>
    /// Gets the files the tools work on.
    /// </summary>
    public required PromptFileView View { get; init; }

    /// <summary>
    /// Gets the tool of the provider, which may bring abilities of its own.
    /// </summary>
    public required IPromptEngine Engine { get; init; }

    /// <summary>
    /// Gets the model the prompt runs on, or <see langword="null" /> when it is not known.
    /// </summary>
    public PromptModel? Model { get; init; }

    /// <summary>
    /// Gets a value indicating whether the session is a helper of another, which hands on no tasks.
    /// </summary>
    public bool IsHelper { get; init; }
}
