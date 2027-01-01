namespace Markwardt.LiveAi;

/// <summary>
/// The connectors of a Claude account, which Claude Code knows as servers it reaches through the account.
/// </summary>
internal interface IClaudeConnectors
{
    /// <summary>
    /// Lists the connectors.
    /// </summary>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The connectors.</returns>
    /// <exception cref="PromptException">The tool is missing or did not answer.</exception>
    Task<IReadOnlyList<PromptConnector>> List(CancellationToken cancellation = default);

    /// <summary>
    /// Finds what lets a session have some of them. What the account has is kept for a while.
    /// </summary>
    /// <param name="names">The connectors, by identifier or name.</param>
    /// <param name="cancellation">Cancels the search.</param>
    /// <returns>The access.</returns>
    /// <exception cref="PromptException">The account does not have one of them, or the tool is missing or did not answer.</exception>
    Task<ClaudeConnectorAccess> Find(IReadOnlyList<string> names, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="start">Describes the tool on the account, with the given arguments.</param>
internal sealed class ClaudeConnectors(Func<IReadOnlyList<string>, ProcessStartInfo> start) : IClaudeConnectors
{
    private readonly ITurnRunner runner = new TurnRunner();

    private readonly IKept<IReadOnlyList<Server>> kept = new Kept<IReadOnlyList<Server>>();

    private readonly string prefix = "claude.ai ";

    // The connectors turn up some time after the tool has started, and nothing says when they all have.
    private readonly TimeSpan pause = TimeSpan.FromSeconds(1);

    private readonly int settled = 3;

    private readonly int looks = 15;

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptConnector>> List(CancellationToken cancellation = default)
        => Connectors(await Read(cancellation));

    /// <inheritdoc />
    public async Task<ClaudeConnectorAccess> Find(IReadOnlyList<string> names, CancellationToken cancellation = default)
    {
        IReadOnlyList<Server> servers = await kept.Get(async token =>
        {
            IReadOnlyList<Server> read = await Read(token);
            _ = Connectors(read).Choose(names);
            return read;
        }, cancellation);
        IReadOnlyList<PromptConnector> chosen = Connectors(servers).Choose(names);
        Server[] given = [.. servers.Where(server => server.Connector is { } connector && chosen.Contains(connector))];

        return new ClaudeConnectorAccess
        {
            Addresses = [.. given.Select(server => server.Address)],
            Refused = [.. servers.Except(given).Select(server => server.Name)],
            Tools = [.. given.Select(server => $"mcp__{Regex.Replace(Regex.Replace(server.Name, "[^a-zA-Z0-9_-]", "_", RegexOptions.CultureInvariant), "_+", "_", RegexOptions.CultureInvariant).Trim('_')}")]
        };
    }

    private IReadOnlyList<PromptConnector> Connectors(IReadOnlyList<Server> servers)
        => [.. servers.Select(server => server.Connector).OfType<PromptConnector>()];

    private async Task<IReadOnlyList<Server>> Read(CancellationToken cancellation)
    {
        // Only servers at an address are let in, so that looking starts no program of the user's.
        string settings = new JsonObject { ["allowedMcpServers"] = new JsonArray(new JsonObject { ["serverUrl"] = "https://*" }) }.ToJsonString();
        await using IToolDialog dialog = new ClaudeDialog(runner.Start("Claude Code", start(["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--no-session-persistence", "--permission-mode", "dontAsk", "--tools", string.Empty, "--setting-sources", "user", "--settings", settings])));
        await dialog.Ask("Claude Code", "initialize", null, cancellation);
        IReadOnlyList<Server> servers = [];
        int same = 0;

        for (int look = 0; look < looks && same < settled; look++)
        {
            await Task.Delay(pause, cancellation);
            IReadOnlyList<Server> now = Servers(await dialog.Ask("Claude Code", "mcp_status", null, cancellation));
            same = now.SequenceEqual(servers) && !now.Any(server => server.IsPending) ? same + 1 : 0;
            servers = now;
        }

        return servers;
    }

    private IReadOnlyList<Server> Servers(JsonElement status)
        => status.ValueKind == JsonValueKind.Object && status.TryGetProperty("mcpServers", out JsonElement servers) && servers.ValueKind == JsonValueKind.Array
            ? [.. servers.EnumerateArray().Where(server => Text(server, "name") is not null).Select(Entry)]
            : [];

    private Server Entry(JsonElement server)
    {
        string name = Text(server, "name")!;
        string? state = Text(server, "status");
        JsonElement config = server.TryGetProperty("config", out JsonElement found) ? found : default;
        bool linked = Text(server, "scope") == "claudeai" && name.StartsWith(prefix, StringComparison.Ordinal) && Text(config, "url") is not null;

        return new Server(name, Text(config, "url") ?? string.Empty, state == "pending", linked ? new PromptConnector { Id = Text(config, "id") ?? name, Name = name[prefix.Length..], IsUsable = state == "connected" } : null);
    }

    private string? Text(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed record Server(string Name, string Address, bool IsPending, PromptConnector? Connector);
}
