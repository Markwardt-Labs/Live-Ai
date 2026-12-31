namespace Markwardt.LiveAi;

/// <summary>
/// The setup of a session that runs on GitHub Copilot (<c>copilot</c>). The provider is experimental.
/// </summary>
public sealed record CopilotSetup : PromptSetup
{
    /// <summary>
    /// Gets the GitHub token to sign in with, or <see langword="null" /> for the one of the environment (<see cref="PromptEnvironment.CopilotApiKey" />) and, when that is not set either, Copilot's own sign in (<c>copilot login</c>) or that of the GitHub CLI. A token in the application's environment variables is not used. The token the session is created with, whichever it is, is stored with the session, in plain text in its file in the data folder (readable by the current user only on Linux and macOS), so a session that is loaded runs on the same token.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Gets the model that runs for each capability, by a name <see cref="IPrompter.ListModels" /> reports, or <see langword="null" />, the default, to have the library tell them apart. A named model the account does not offer is passed over for the library's choice, and a <see cref="PromptNoticeEvent" /> says so. It is stored with the session.
    /// </summary>
    public PromptCapabilityModels? Models { get; init; }

    /// <summary>
    /// Describes the members for <see cref="object.ToString" />, with the token hidden, so it does not end up in a log or a failure message.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    protected override bool PrintMembers(StringBuilder builder)
    {
        base.PrintMembers(builder);
        builder.Append(", ");
        builder.Append("ApiKey = ").Append(ApiKey is null ? string.Empty : "***");

        if (Models is not null)
        {
            builder.Append(", Models = ").Append(Models);
        }

        return true;
    }
}
