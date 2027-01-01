namespace Markwardt.LiveAi;

/// <summary>
/// A service that is linked to the user's account with the provider, such as their calendar: a connector of Claude, an app of Codex.
/// </summary>
public sealed record PromptConnector
{
    /// <summary>
    /// Gets the provider's identifier of the connector, which a setup can name it by (<see cref="ClaudeSetup.Connectors" />, <see cref="CodexSetup.Connectors" />).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets what the connector is called, which a setup can name it by too.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether its tools can be used now. One that is not has to be connected again with the provider.
    /// </summary>
    public required bool IsUsable { get; init; }
}
