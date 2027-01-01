namespace Markwardt.LiveAi;

/// <summary>
/// What a session runs its prompts with, which belongs together and changes only as a whole.
/// </summary>
/// <param name="Engine">The tool of the provider.</param>
/// <param name="Service">The tool service of the provider.</param>
/// <param name="ApiKey">The API key, or <see langword="null" /> for the configured sign in.</param>
/// <param name="Account">The folder of the account it runs under, or <see langword="null" /> for the one of the environment.</param>
internal sealed record PromptRoute(IPromptEngine Engine, IPromptToolService Service, string? ApiKey, string? Account = null)
{
    /// <summary>
    /// Finds what the conversation of a segment is read, moved and deleted with, which needs no key.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="PromptException">The segment has no setup.</exception>
    public IPromptEngine EngineOf(PromptSegment segment)
        => Holds(segment) ? Engine : Stored(segment).Service.Engine;

    /// <summary>
    /// Finds what a segment is run with again.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <returns>The route.</returns>
    /// <exception cref="PromptException">The segment has no setup, or nothing can be run with it now.</exception>
    public PromptRoute Of(PromptSegment segment)
    {
        if (Holds(segment))
        {
            return this;
        }

        PromptHelperRoute found = Stored(segment);
        return found.Problem is { } problem ? throw new PromptException(problem) : found.ToRoute();
    }

    /// <summary>
    /// Tells whether another route leads to the same conversations: to the same account of the same provider.
    /// </summary>
    /// <param name="other">The other route.</param>
    /// <returns>Whether it does.</returns>
    public bool Shares(PromptRoute other)
        => Engine.Provider == other.Engine.Provider && Account == other.Account;

    private bool Holds(PromptSegment segment)
        => segment.Provider == Engine.Provider && segment.Setup.AccountFolder == Account;

    private PromptHelperRoute Stored(PromptSegment segment)
        => Service.Route(segment.Setup ?? throw new PromptException(PromptFailureKind.Configuration, "The session was stored without the setup of one of the providers it ran on.", "missing_setup"), segment.FromEnvironment);

    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Engine = ").Append(Engine.Identifier).Append(", ApiKey = ").Append(ApiKey is null ? string.Empty : "***");
        return true;
    }
}
