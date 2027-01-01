namespace Markwardt.LiveAi;

/// <summary>
/// One thing an engine's command line tool reports while it works on a prompt.
/// </summary>
internal sealed record PromptEngineEvent
{
    /// <summary>
    /// Makes the event of a failure.
    /// </summary>
    /// <param name="failure">What went wrong.</param>
    /// <returns>The event.</returns>
    public static PromptEngineEvent Failed(PromptFailure failure)
        => new() { Kind = PromptEngineEventKind.Failed, Text = failure.Message, Failure = failure };

    /// <summary>
    /// Makes the event of something that is not text.
    /// </summary>
    /// <param name="output">What happened.</param>
    /// <returns>The event.</returns>
    public static PromptEngineEvent Happened(PromptEvent output)
        => new() { Kind = PromptEngineEventKind.Event, Event = output };

    /// <summary>
    /// Makes the event of the state of an MCP server.
    /// </summary>
    /// <param name="name">The name of the server.</param>
    /// <param name="status">The state in the words of the tool.</param>
    /// <param name="error">Why it failed, or <see langword="null" /> when the tool gives no reason.</param>
    /// <returns>The event, or none while the tool is still connecting.</returns>
    public static IReadOnlyList<PromptEngineEvent> Server(string? name, string? status, string? error = null)
        => (name, status) switch
        {
            (null, _) => [],
            (_, "connected" or "ready") => [Happened(new PromptServerEvent { Name = name, State = PromptServerState.Connected })],
            (_, "failed") => [Happened(new PromptServerEvent { Name = name, State = PromptServerState.Failed, Error = string.IsNullOrWhiteSpace(error) ? null : error })],
            (_, "needs-auth" or "needs_auth") => [Happened(new PromptServerEvent { Name = name, State = PromptServerState.Failed, Error = string.IsNullOrWhiteSpace(error) ? "The server wants a sign in." : error })],
            _ => []
        };

    /// <summary>
    /// Gets what happened.
    /// </summary>
    public required PromptEngineEventKind Kind { get; init; }

    /// <summary>
    /// Gets the session identifier for <see cref="PromptEngineEventKind.Session" />, the reply text for <see cref="PromptEngineEventKind.Reply" />, the <see cref="PromptInput.Id" /> for <see cref="PromptEngineEventKind.Read" /> or the failure for <see cref="PromptEngineEventKind.Failed" />.
    /// </summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>
    /// Gets what happened for <see cref="PromptEngineEventKind.Event" />.
    /// </summary>
    public PromptEvent? Event { get; init; }

    /// <summary>
    /// Gets what is known about the failure for <see cref="PromptEngineEventKind.Failed" /> and <see cref="PromptEngineEventKind.Uncompacted" />, or the limit that was reached for <see cref="PromptEngineEventKind.Limited" />.
    /// </summary>
    public PromptFailure? Failure { get; init; }

    /// <summary>
    /// Gets the failure a <see cref="PromptEngineEventKind.Failed" /> event reports.
    /// </summary>
    public PromptFailure Cause => Failure ?? new PromptFailure { Kind = PromptFailureKind.Unknown, Message = Text };
}
