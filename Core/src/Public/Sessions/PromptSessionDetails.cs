namespace Markwardt.LiveAi;

/// <summary>
/// What is stored of a session, as <see cref="IPrompter.Read" /> returns it.
/// </summary>
public sealed record PromptSessionDetails
{
    /// <summary>
    /// Gets what <see cref="IPrompter.List" /> tells of the session.
    /// </summary>
    public required PromptSessionInfo Info { get; init; }

    /// <summary>
    /// Gets the setup the session runs with, with the workspace it was given and an API key it was given (one of the environment is not stored), or <see langword="null" /> for a session that was stored without one, which cannot be loaded.
    /// </summary>
    public PromptSetup? Setup { get; init; }

    /// <summary>
    /// Gets the stored configuration, every part of it set, in the form <see cref="IPrompter.Create" /> takes. The tools, servers, asker and search are not stored, so they are <see langword="null" />.
    /// </summary>
    public required PromptSessionOptions Options { get; init; }
}
