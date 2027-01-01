namespace Markwardt.LiveAi;

/// <summary>
/// The tool connected to one of the application's MCP servers (<see cref="IPromptSessionTransientConfiguration.McpServers" />) or could not. It comes once the tool says so, which is with the first prompt that has the server, and again only when the state changed.
/// </summary>
public sealed record PromptServerEvent : PromptEvent
{
    /// <summary>
    /// Gets the name of the server.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets whether the AI has the server.
    /// </summary>
    public required PromptServerState State { get; init; }

    /// <summary>
    /// Gets why the server failed in the words of the tool, or <see langword="null" /> when it is connected or the tool gives no reason.
    /// </summary>
    public string? Error { get; init; }
}
