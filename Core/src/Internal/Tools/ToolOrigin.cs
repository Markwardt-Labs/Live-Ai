namespace Markwardt.LiveAi;

/// <summary>
/// The call of a tool, and the background task, that some work was started by.
/// </summary>
/// <param name="Call">Tells the identifier of the call, or <see langword="null" /> when nothing does.</param>
/// <param name="TaskId">The identifier of the background task, or <see langword="null" /> for work the call waits for.</param>
internal sealed record ToolOrigin(Func<string?>? Call, string? TaskId)
{
    /// <summary>
    /// Gets the identifier of the call as far as it is known now.
    /// </summary>
    public string? CallId => Call?.Invoke();
}
