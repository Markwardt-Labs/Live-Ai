namespace Markwardt.LiveAi;

/// <summary>
/// What lets Claude Code have some connectors of the account, and no server besides them and the session's own.
/// </summary>
internal sealed record ClaudeConnectorAccess
{
    /// <summary>
    /// Gets the addresses of the connectors.
    /// </summary>
    public required IReadOnlyList<string> Addresses { get; init; }

    /// <summary>
    /// Gets the names of the other servers of the account and the user, which are refused by name too, as the user's own settings can let more in.
    /// </summary>
    public required IReadOnlyList<string> Refused { get; init; }

    /// <summary>
    /// Gets the names the tools of the connectors are allowed by.
    /// </summary>
    public required IReadOnlyList<string> Tools { get; init; }

    /// <summary>
    /// Writes the settings a session is started with.
    /// </summary>
    /// <param name="servers">The session's own servers.</param>
    /// <returns>The settings.</returns>
    public string Settings(IReadOnlyList<PromptEngineServer> servers)
    {
        JsonArray allowed = new([.. Addresses.Concat(servers.Select(server => server.Url).OfType<string>()).Select(address => new JsonObject { ["serverUrl"] = address })]);

        foreach (PromptEngineServer server in servers.Where(server => server.Url is null))
        {
            allowed.Add((JsonNode)new JsonObject { ["serverCommand"] = new JsonArray([server.Command, .. server.Arguments.Select(argument => (JsonNode?)argument)]) });
        }

        HashSet<string> own = [.. servers.Select(server => server.Name)];
        return new JsonObject { ["allowedMcpServers"] = allowed, ["deniedMcpServers"] = new JsonArray([.. Refused.Where(name => !own.Contains(name)).Select(name => new JsonObject { ["serverName"] = name })]) }.ToJsonString();
    }
}
