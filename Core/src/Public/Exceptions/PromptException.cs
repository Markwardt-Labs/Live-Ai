namespace Markwardt.LiveAi;

/// <summary>
/// What the library was asked could not be done. <see cref="Failure" /> says why, in a form an application can act on: catch the kind you can handle with <c>catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.NotFound)</c>. It is the one exception of the library, besides an <see cref="ArgumentException" /> for a wrong argument of the call itself and an <see cref="OperationCanceledException" /> when the token the caller gave was cancelled.
/// </summary>
/// <remarks>
/// Where one kind has several causes, <see cref="PromptFailure.Code" /> tells them apart, and these codes stay the same:
/// <list type="bullet">
/// <item><description><see cref="PromptFailureKind.NotFound" />: <c>session_missing</c> (no such session is stored), <c>conversation_missing</c> (the session is stored, but the provider no longer has its conversation), <c>point_missing</c> (the history has no such entry) and <c>folder_missing</c> (a folder to give access to).</description></item>
/// <item><description><see cref="PromptFailureKind.WrongState" />: <c>session_open</c> (a stored session is open, here or in another process), <c>session_busy</c> (the session is working or responding), <c>tasks_running</c> (background tasks of the session run) and <c>nothing_unfinished</c> (no work was cut off that could be continued).</description></item>
/// <item><description><see cref="PromptFailureKind.Configuration" />: <c>invalid_setup</c> (the setup cannot be run), <c>shell_writes</c> (a shell is allowed while the workspace is not to be changed), <c>missing_setup</c> (the session was stored without the setup or the model it needs), <c>missing_model</c> (the setup names a model the server does not have) and <c>bad_folder</c> (a folder the application chose for the session cannot be used).</description></item>
/// <item><description><see cref="PromptFailureKind.Authentication" />: <c>missing_environment</c> (the environment no longer has the key or address the session uses), <c>missing_account</c> (the account of the setup is not signed in to), <c>sign_in_failed</c> and <c>sign_in_expired</c> (a sign-in was refused, or not finished in time).</description></item>
/// <item><description><see cref="PromptFailureKind.InvalidRequest" />: <c>connector_missing</c> (the account does not have a connector the setup names).</description></item>
/// <item><description><see cref="PromptFailureKind.ToolMissing" />: <c>unsupported_version</c> (the tool is there, but too old).</description></item>
/// </list>
/// Other codes are the tool's own.
/// </remarks>
public sealed class PromptException : Exception
{
    /// <summary>
    /// Makes the exception for a session that is not stored.
    /// </summary>
    /// <param name="id">The identifier that was asked for.</param>
    /// <returns>The exception.</returns>
    internal static PromptException NotStored(string id)
        => new(PromptFailureKind.NotFound, $"No session is stored under {id}.", "session_missing");

    /// <summary>
    /// Makes the exception for a stored session that cannot be loaded, moved or deleted because it is open.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <returns>The exception.</returns>
    internal static PromptException Open(string id)
        => new(PromptFailureKind.WrongState, $"The session {id} is open. Close it first, where it was opened.", "session_open");

    /// <summary>
    /// Makes the exception for a session that is working or responding when it has to wait.
    /// </summary>
    /// <param name="message">What was refused.</param>
    /// <returns>The exception.</returns>
    internal static PromptException Busy(string message)
        => new(PromptFailureKind.WrongState, message, "session_busy");

    /// <summary>
    /// Makes the exception for a workspace folder that does not exist.
    /// </summary>
    /// <param name="path">The folder, as it was given.</param>
    /// <returns>The exception.</returns>
    internal static PromptException NoWorkspace(string? path)
        => new(PromptFailureKind.WorkspaceMissing, $"The workspace folder '{path}' does not exist.");

    /// <summary>
    /// Makes the exception for a setup that cannot be run.
    /// </summary>
    /// <param name="message">What is wrong with it.</param>
    /// <returns>The exception.</returns>
    internal static PromptException BadSetup(string message)
        => new(PromptFailureKind.Configuration, message, "invalid_setup");

    /// <summary>
    /// Makes the exception for an answer that cannot be used.
    /// </summary>
    /// <param name="message">What is wrong with it.</param>
    /// <param name="output">The last message the AI wrote, or <see langword="null" /> for none.</param>
    /// <param name="cause">The error behind it, if any.</param>
    /// <returns>The exception.</returns>
    internal static PromptException BadOutput(string message, string? output = null, Exception? cause = null)
        => new(PromptFailureKind.InvalidOutput, message, null, output, cause);

    /// <summary>
    /// Makes the exception for a request that was interrupted.
    /// </summary>
    /// <param name="output">The text the AI had written, or <see langword="null" /> for none.</param>
    /// <returns>The exception.</returns>
    internal static PromptException Interrupted(string? output)
        => new(PromptFailureKind.Interrupted, "The request was interrupted before the AI had answered it.", null, output);

    /// <summary>
    /// Makes the exception for a session that was closed.
    /// </summary>
    /// <param name="cause">The error the closing showed as, if any.</param>
    /// <returns>The exception.</returns>
    internal static PromptException Closed(Exception? cause = null)
        => new(PromptFailureKind.Disposed, "The session was closed.", null, null, cause);

    /// <summary>
    /// Refuses a session that was closed.
    /// </summary>
    /// <param name="isClosed">Whether it was.</param>
    /// <exception cref="PromptException">It was closed.</exception>
    internal static void ThrowIfClosed(bool isClosed)
    {
        if (isClosed)
        {
            throw Closed();
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptException" /> class.
    /// </summary>
    /// <param name="failure">What went wrong.</param>
    /// <param name="output">The text the AI had written, or <see langword="null" /> for none.</param>
    /// <param name="innerException">The error behind it, if any.</param>
    public PromptException(PromptFailure failure, string? output = null, Exception? innerException = null)
        : base(failure.Message, innerException)
    {
        Failure = failure;
        Output = output;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptException" /> class for a failure of no particular kind.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The error behind it, if any.</param>
    internal PromptException(string message, Exception? innerException = null)
        : this(new PromptFailure { Kind = PromptFailureKind.Unknown, Message = message }, null, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptException" /> class for a failure of some kind, which counts as retryable as its kind does.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="message">What went wrong.</param>
    /// <param name="code">What tells it from others of the kind, if anything does.</param>
    /// <param name="output">The text the AI had written, if any.</param>
    /// <param name="innerException">The error behind it, if any.</param>
    public PromptException(PromptFailureKind kind, string message, string? code = null, string? output = null, Exception? innerException = null)
        : this(new PromptFailure { Kind = kind, Message = message, Code = code, IsRetryable = kind.IsRetryable }, output, innerException)
    {
    }

    /// <summary>
    /// Gets what went wrong, in a form an application can act on.
    /// </summary>
    public PromptFailure Failure { get; }

    /// <summary>
    /// Gets the text the AI had written when the request failed or was interrupted, or the last message it wrote when a structured answer was asked for, or <see langword="null" /> when there is none.
    /// </summary>
    public string? Output { get; }

    /// <summary>
    /// Adds the text the AI had written, where the exception has none.
    /// </summary>
    /// <param name="output">The text, which may be empty.</param>
    /// <returns>This exception when there is nothing to add, and otherwise one around it.</returns>
    internal PromptException With(string? output)
        => Output is not null || string.IsNullOrEmpty(output) ? this : new(Failure, output, this);
}
