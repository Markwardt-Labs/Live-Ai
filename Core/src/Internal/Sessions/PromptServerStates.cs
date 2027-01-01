namespace Markwardt.LiveAi;

/// <summary>
/// What is known of the application's MCP servers, so that each state is reported once: some tools tell it with every prompt, and each again when its process was started again.
/// </summary>
internal interface IPromptServerStates
{
    /// <summary>
    /// Takes what a tool says of a server.
    /// </summary>
    /// <param name="servers">The servers of the application the work runs with.</param>
    /// <param name="happened">What the tool says.</param>
    /// <returns>Whether it is to be reported: the server is one of the application's and had another state, or none.</returns>
    bool Take(IReadOnlyDictionary<string, PromptMcpServer> servers, PromptServerEvent happened);
}

/// <inheritdoc />
internal sealed class PromptServerStates : IPromptServerStates
{
    private readonly Dictionary<string, (PromptMcpServer Server, PromptServerState State)> states = [];

    /// <inheritdoc />
    public bool Take(IReadOnlyDictionary<string, PromptMcpServer> servers, PromptServerEvent happened)
    {
        foreach (string gone in states.Keys.Where(name => !servers.ContainsKey(name)).ToArray())
        {
            states.Remove(gone);
        }

        if (!servers.TryGetValue(happened.Name, out PromptMcpServer? known) || (states.TryGetValue(happened.Name, out (PromptMcpServer Server, PromptServerState State) last) && last == (known, happened.State)))
        {
            return false;
        }

        states[happened.Name] = (known, happened.State);
        return true;
    }
}
