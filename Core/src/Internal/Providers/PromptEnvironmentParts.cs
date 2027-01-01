namespace Markwardt.LiveAi;

/// <summary>
/// What a session runs with that its setup did not name and that came from the <see cref="PromptEnvironment" />. It is stored in place of the values, which are read from the environment again at each load.
/// </summary>
[Flags]
internal enum PromptEnvironmentParts
{
    /// <summary>
    /// Nothing: the session runs with what its setup names, or on the tool's own sign in.
    /// </summary>
    None = 0,

    /// <summary>
    /// The API key.
    /// </summary>
    ApiKey = 1,

    /// <summary>
    /// The address of the API.
    /// </summary>
    Address = 2
}
