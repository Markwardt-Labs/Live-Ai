namespace Markwardt.LiveAi;

/// <summary>
/// What it takes to run a session on the provider of a setup: a helper, one that is given another setup, or an earlier part of one.
/// </summary>
/// <param name="Service">The tool service of the provider, whose engine is shared with the sessions of that setup.</param>
/// <param name="Setup">The setup as it was given.</param>
/// <param name="ApiKey">The API key to run with, or <see langword="null" /> to use the configured sign in.</param>
/// <param name="FromEnvironment">What it runs with that came from the environment.</param>
/// <param name="Problem">Why nothing can be run with the setup now, such as a key the environment no longer has, or <see langword="null" />. The files of a conversation can be worked with all the same.</param>
internal sealed record PromptHelperRoute(IPromptToolService Service, PromptSetup Setup, string? ApiKey, PromptEnvironmentParts FromEnvironment = PromptEnvironmentParts.None, PromptFailure? Problem = null)
{
    /// <summary>
    /// Gets what a session runs its prompts with on this route.
    /// </summary>
    /// <returns>The route of a session.</returns>
    public PromptRoute ToRoute()
        => new(Service.Engine, Service, ApiKey, Setup.AccountFolder);

    /// <summary>
    /// Describes the members for <see cref="object.ToString" />, with the API key hidden.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Setup = ").Append(Setup).Append(", ApiKey = ").Append(ApiKey is null ? string.Empty : "***").Append(", FromEnvironment = ").Append(FromEnvironment);
        return true;
    }
}
