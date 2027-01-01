namespace Markwardt.LiveAi;

/// <summary>
/// What a tool service creates a session with.
/// </summary>
internal sealed record PromptToolServiceOptions
{
    /// <summary>
    /// Gets the API key, or <see langword="null" /> for the sign in already configured in the tool.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Gets the setup the session is created with, which is stored with it so that it can be loaded by its identifier alone, or <see langword="null" /> when there are none to store.
    /// </summary>
    public PromptSetup? Setup { get; init; }

    /// <summary>
    /// Gets what the session runs with that came from the environment and not from <see cref="Setup" />, which is stored in place of it.
    /// </summary>
    public PromptEnvironmentParts FromEnvironment { get; init; }

    /// <summary>
    /// Gets a value indicating whether the session is made for one piece of work, after which its maker deletes it.
    /// </summary>
    public bool IsTemporary { get; init; }

    /// <summary>
    /// Gets the environment the session runs in, or <see langword="null" /> for an empty one.
    /// </summary>
    public PromptEnvironment? Environment { get; init; }

    /// <summary>
    /// Gets what the session is given, or <see langword="null" /> for nothing.
    /// </summary>
    public PromptSessionOptions? Given { get; init; }

    /// <summary>
    /// Gets the folder the session works in, or <see langword="null" /> for none, which for a stored session is the one it has.
    /// </summary>
    public string? WorkspacePath { get; init; }

    /// <summary>
    /// Describes the members for <see cref="object.ToString" />, with the API key hidden, so it does not end up in a log or a failure message.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("ApiKey = ").Append(ApiKey is null ? string.Empty : "***");
        builder.Append(", Environment = ").Append(Environment);
        builder.Append(", Given = ").Append(Given);
        builder.Append(", Setup = ").Append(Setup);
        builder.Append(", FromEnvironment = ").Append(FromEnvironment);
        builder.Append(", IsTemporary = ").Append(IsTemporary);
        builder.Append(", WorkspacePath = ").Append(WorkspacePath);
        return true;
    }
}
