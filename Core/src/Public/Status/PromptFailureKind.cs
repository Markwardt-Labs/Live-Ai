namespace Markwardt.LiveAi;

/// <summary>
/// What kind of thing went wrong, told by the library or from what the tool reports, and never from the wording of a message.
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
    ToolMissing,

    /// <summary>
    /// What was asked for does not exist: the session, its conversation, an entry of its history, or a folder.
    /// </summary>
    NotFound,

    /// <summary>
    /// What was asked for is not possible in the state the session is in: it is working, responding, or open when it has to be closed.
    /// </summary>
    WrongState,

    /// <summary>
    /// The AI gave no answer, or one that does not follow the schema or is not of the type that was asked for.
    /// </summary>
    InvalidOutput,

    /// <summary>
    /// The request was interrupted before the AI had answered it.
    /// </summary>
    Interrupted,

    /// <summary>
    /// The provider or the system cannot do what was asked for.
    /// </summary>
    Unsupported,

    /// <summary>
    /// The workspace folder does not exist.
    /// </summary>
    WorkspaceMissing,

    /// <summary>
    /// A setup or the environment holds something that cannot be used.
    /// </summary>
    Configuration,

    /// <summary>
    /// The session or the prompter was closed, before or while it was asked.
    /// </summary>
    Disposed
}
