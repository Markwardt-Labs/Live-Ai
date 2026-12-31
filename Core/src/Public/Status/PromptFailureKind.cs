namespace Markwardt.LiveAi;

/// <summary>
/// What kind of thing went wrong, told from what the tool reports and never from the wording of a message.
/// </summary>
public enum PromptFailureKind
{
    /// <summary>
    /// The tool did not say in a way the library recognizes.
    /// </summary>
    Unknown,

    /// <summary>
    /// The plan's allowance is used up until it resets.
    /// </summary>
    UsageLimit,

    /// <summary>
    /// There were too many requests for the moment, which passes in seconds or minutes.
    /// </summary>
    RateLimit,

    /// <summary>
    /// The sign in or the API key is missing or was refused.
    /// </summary>
    Authentication,

    /// <summary>
    /// The provider has too much to do.
    /// </summary>
    Overloaded,

    /// <summary>
    /// The provider could not be reached, or the connection to it broke.
    /// </summary>
    Connection,

    /// <summary>
    /// The conversation does not fit in the model's context window.
    /// </summary>
    ContextFull,

    /// <summary>
    /// The provider would not answer what was asked.
    /// </summary>
    Refused,

    /// <summary>
    /// The provider rejected the request as malformed.
    /// </summary>
    InvalidRequest,

    /// <summary>
    /// The tool is not installed, cannot be started or is older than the library supports.
    /// </summary>
    ToolMissing
}
