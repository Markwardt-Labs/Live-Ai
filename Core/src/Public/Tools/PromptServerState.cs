namespace Markwardt.LiveAi;

/// <summary>
/// Whether the AI has an MCP server of the application.
/// </summary>
public enum PromptServerState
{
    /// <summary>
    /// The server is connected, so the AI has its tools.
    /// </summary>
    Connected,

    /// <summary>
    /// The server could not be started or reached, or refused the connection, so the AI works without its tools.
    /// </summary>
    Failed
}
