namespace Markwardt.LiveAi;

/// <summary>
/// The connectors of a ChatGPT account, which Codex calls apps.
/// </summary>
internal interface ICodexConnectors
{
    /// <summary>
    /// Lists the connectors.
    /// </summary>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The connectors.</returns>
    /// <exception cref="PromptException">The tool is missing or did not answer.</exception>
    Task<IReadOnlyList<PromptConnector>> List(CancellationToken cancellation = default);

    /// <summary>
    /// Finds some of them. What the account has is kept for a while.
    /// </summary>
    /// <param name="names">The connectors, by identifier or name.</param>
    /// <param name="cancellation">Cancels the search.</param>
    /// <returns>Their identifiers.</returns>
    /// <exception cref="PromptException">The account does not have one of them, or the tool is missing or did not answer.</exception>
    Task<IReadOnlyList<string>> Find(IReadOnlyList<string> names, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="start">Describes the tool on the account, with the given arguments.</param>
/// <param name="home">Makes the folder sessions run in, which has the sign-in and none of the user's settings.</param>
internal sealed class CodexConnectors(Func<IReadOnlyList<string>, ProcessStartInfo> start, Func<string> home) : ICodexConnectors
{
    private readonly ITurnRunner runner = new TurnRunner();

    private readonly IKept<IReadOnlyList<PromptConnector>> kept = new Kept<IReadOnlyList<PromptConnector>>();

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptConnector>> List(CancellationToken cancellation = default)
    {
        ProcessStartInfo asking = start(["app-server", "-c", "features.apps=true", "-c", "features.plugins=false"]);
        asking.Environment["CODEX_HOME"] = home();
        await using CodexDialog dialog = new(runner.Start("Codex", asking));
        await dialog.Begin(cancellation);
        JsonElement result = await dialog.Ask("Codex", "app/installed", new JsonObject { ["forceRefresh"] = true }, cancellation);

        return result.ValueKind == JsonValueKind.Object && result.TryGetProperty("apps", out JsonElement apps) && apps.ValueKind == JsonValueKind.Array
            ? [.. apps.EnumerateArray().Where(app => Text(app, "id") is not null).Select(app => new PromptConnector { Id = Text(app, "id")!, Name = Text(app, "runtimeName") ?? Text(app, "id")!, IsUsable = app.TryGetProperty("callable", out JsonElement callable) && callable.ValueKind == JsonValueKind.True })]
            : [];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> Find(IReadOnlyList<string> names, CancellationToken cancellation = default)
        => [.. (await kept.Get(async token => (await List(token)).Choose(names), cancellation)).Select(connector => connector.Id)];

    private string? Text(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
