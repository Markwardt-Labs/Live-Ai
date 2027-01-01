namespace Markwardt.LiveAi;

/// <summary>
/// What the library reports about the work of its sessions to the caller's logger, if there is one.
/// </summary>
internal interface IPromptLog
{
    /// <summary>
    /// Reports that a session changed state.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="state">The new state.</param>
    void State(string sessionId, PromptSessionState state);

    /// <summary>
    /// Gets what reports the type and size of each message of a session's tool process.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <returns>The trace, or <see langword="null" /> when trace messages are not logged.</returns>
    IPromptTrace? Trace(string sessionId);

    /// <summary>
    /// Reports what became of input given while the AI was working.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="taken">Whether the running process took the input into its work, and otherwise it waits for the next work.</param>
    void Steered(string sessionId, bool taken);

    /// <summary>
    /// Reports that a process of the tool was started for a session.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="engine">The tool.</param>
    void ProcessStarted(string sessionId, string engine);

    /// <summary>
    /// Reports that the process of the tool is ended because the session was idle.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    void ProcessReleased(string sessionId);

    /// <summary>
    /// Reports that the server that offers the session's tools to the AI was started.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="tools">How many tools it offers.</param>
    void ToolServerStarted(string sessionId, int tools);

    /// <summary>
    /// Reports work of a session that failed.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="exception">The failure.</param>
    void WorkFailed(string sessionId, Exception exception);

    /// <summary>
    /// Reports that a watcher of a session's events threw. It is still given the events that follow.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="exception">What it threw.</param>
    void WatcherFailed(string sessionId, Exception exception);

    /// <summary>
    /// Reports a part of closing a session that failed, after which the others were still done.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="exception">The failure.</param>
    void CloseFailed(string sessionId, Exception exception);

    /// <summary>
    /// Reports that a session was branched, rewound or attached to another conversation.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="what">What was done.</param>
    void Moved(string sessionId, string what);

    /// <summary>
    /// Reports that what a loaded session was stored with was changed to fit the model as it is now.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="what">What was changed.</param>
    void ModelChanged(string sessionId, string what);

    /// <summary>
    /// Reports a problem with the storage of a session, such as files that could not be moved to disk.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <param name="what">What went wrong.</param>
    void StorageProblem(string sessionId, string what);
}

/// <inheritdoc />
internal sealed partial class PromptLog : IPromptLog
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptLog" /> class.
    /// </summary>
    /// <param name="logger">The caller's logger, or <see langword="null" /> to report nothing.</param>
    public PromptLog(ILogger? logger)
        => this.logger = logger ?? NullLogger.Instance;

    private readonly ILogger logger;

    /// <inheritdoc />
    public IPromptTrace? Trace(string sessionId)
        => logger.IsEnabled(LogLevel.Trace) ? new PromptTrace((direction, type, size) => Protocol(sessionId, direction, type, size)) : null;

    [LoggerMessage(EventId = 11, Level = LogLevel.Trace, Message = "Session {SessionId}: {Direction} {Type} ({Size} bytes).")]
    private partial void Protocol(string sessionId, string direction, string type, int size);

    /// <inheritdoc />
    [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "Session {SessionId} is now {State}.")]
    public partial void State(string sessionId, PromptSessionState state);

    /// <inheritdoc />
    [LoggerMessage(EventId = 2, Level = LogLevel.Debug, Message = "Session {SessionId} gave input to the running work (taken: {Taken}).")]
    public partial void Steered(string sessionId, bool taken);

    /// <inheritdoc />
    [LoggerMessage(EventId = 3, Level = LogLevel.Debug, Message = "Session {SessionId} started a {Engine} process.")]
    public partial void ProcessStarted(string sessionId, string engine);

    /// <inheritdoc />
    [LoggerMessage(EventId = 20, Level = LogLevel.Debug, Message = "Session {SessionId} was idle, so its process is ended until it is needed.")]
    public partial void ProcessReleased(string sessionId);

    /// <inheritdoc />
    [LoggerMessage(EventId = 4, Level = LogLevel.Debug, Message = "Session {SessionId} started the tool server with {Tools} tools.")]
    public partial void ToolServerStarted(string sessionId, int tools);

    /// <inheritdoc />
    public void WorkFailed(string sessionId, Exception exception)
    {
        // What is wrong with an answer is told in the words of the answer, which are not for the log.
        if (exception is PromptException { Failure.Kind: PromptFailureKind.InvalidOutput })
        {
            AnswerRefused(sessionId);
        }
        else
        {
            Failed(sessionId, exception);
        }
    }

    [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "Work of session {SessionId} failed.")]
    private partial void Failed(string sessionId, Exception exception);

    [LoggerMessage(EventId = 21, Level = LogLevel.Warning, Message = "Work of session {SessionId} failed: the AI wrote no answer that follows the schema.")]
    private partial void AnswerRefused(string sessionId);

    /// <inheritdoc />
    [LoggerMessage(EventId = 12, Level = LogLevel.Warning, Message = "A part of closing session {SessionId} failed.")]
    public partial void CloseFailed(string sessionId, Exception exception);

    /// <inheritdoc />
    [LoggerMessage(EventId = 18, Level = LogLevel.Warning, Message = "A watcher of session {SessionId} threw.")]
    public partial void WatcherFailed(string sessionId, Exception exception);

    /// <inheritdoc />
    [LoggerMessage(EventId = 8, Level = LogLevel.Information, Message = "Session {SessionId}: {What}.")]
    public partial void Moved(string sessionId, string what);

    /// <inheritdoc />
    [LoggerMessage(EventId = 9, Level = LogLevel.Information, Message = "Session {SessionId}: {What}.")]
    public partial void ModelChanged(string sessionId, string what);

    /// <inheritdoc />
    [LoggerMessage(EventId = 10, Level = LogLevel.Warning, Message = "Session {SessionId}: {What}")]
    public partial void StorageProblem(string sessionId, string what);
}
