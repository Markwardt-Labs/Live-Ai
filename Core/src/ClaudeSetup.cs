namespace Markwardt.LiveAi;

/// <summary>
/// The setup of a session that runs on Claude Code (<c>claude</c>).
/// </summary>
public sealed record ClaudeSetup : PromptSetup
{
    /// <summary>
    /// Gets the API key to use, or <see langword="null" /> for the key of the environment (<see cref="PromptEnvironment.ClaudeApiKey" />) and, when that is not set either, the subscription already signed in to in <c>claude</c>. A key in the application's environment variables is not used. The key the session is created with, whichever it is, is stored with the session, in plain text in its file in the data folder (readable by the current user only on Linux and macOS), so a session that is loaded runs on the same key.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Gets the address of the API, such as that of a proxy or router, or <see langword="null" /> for the one of the environment (<see cref="PromptEnvironment.ClaudeBaseUrl" />) and, when that is not set either, the usual one. An address the application's environment names is not used. Like the key, the address the session is created with is stored with it, so a loaded session sends its key to the same server.
    /// </summary>
    public Uri? BaseUrl { get; init; }

    /// <summary>
    /// Gets the model that runs for each capability, by a name <see cref="IPrompter.ListModels" /> reports, or <see langword="null" />, the default, to have the library tell them apart by their names. A named model the tool does not offer is passed over for the library's choice, and a <see cref="PromptNoticeEvent" /> says so. It is stored with the session.
    /// </summary>
    public PromptCapabilityModels? Models { get; init; }

    /// <summary>
    /// Describes the members for <see cref="object.ToString" />, with the API key hidden, so it does not end up in a log or a failure message.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    protected override bool PrintMembers(StringBuilder builder)
    {
        base.PrintMembers(builder);
        builder.Append(", ");
        builder.Append("ApiKey = ").Append(ApiKey is null ? string.Empty : "***");

        if (BaseUrl is not null)
        {
            builder.Append(", BaseUrl = ").Append(BaseUrl);
        }

        if (Models is not null)
        {
            builder.Append(", Models = ").Append(Models);
        }

        return true;
    }
}
