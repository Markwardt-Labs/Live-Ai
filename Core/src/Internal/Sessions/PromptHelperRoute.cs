namespace Markwardt.LiveAi;

/// <summary>
/// What it takes to run a helper on the provider of a setup.
/// </summary>
/// <param name="Service">The tool service of the provider, whose engine is shared with the sessions of that setup.</param>
/// <param name="Setup">The setup, with the API key of the environment when it had none.</param>
/// <param name="ApiKey">The API key to run with, or <see langword="null" /> to use the configured sign in.</param>
internal sealed record PromptHelperRoute(IPromptToolService Service, PromptSetup Setup, string? ApiKey)
{
    /// <summary>
    /// Describes the members for <see cref="object.ToString" />, with the API key hidden.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Setup = ").Append(Setup).Append(", ApiKey = ").Append(ApiKey is null ? string.Empty : "***");
        return true;
    }
}
