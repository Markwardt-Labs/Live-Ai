namespace Markwardt.LiveAi;

/// <summary>
/// An <see cref="IToolDialog" /> with <c>codex app-server</c>.
/// </summary>
/// <param name="process">The started tool, whose streams are redirected.</param>
internal sealed class CodexDialog(Process process) : LineDialog("Codex", process)
{
    /// <summary>
    /// Begins the conversation, which has to come before anything else.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once the tool takes requests.</returns>
    /// <exception cref="PromptException">The tool stopped or did not answer in time.</exception>
    public async Task Begin(CancellationToken cancellation = default)
    {
        await this.Ask("Codex", "initialize", new JsonObject { ["clientInfo"] = new JsonObject { ["name"] = "Markwardt.LiveAi", ["version"] = "1" }, ["capabilities"] = new JsonObject { ["experimentalApi"] = true } }, cancellation);
        await Write(new JsonObject { ["method"] = "initialized" }, cancellation);
    }

    /// <inheritdoc />
    protected override JsonObject Frame(string id, string method, JsonObject parameters)
        => new() { ["id"] = int.Parse(id, CultureInfo.InvariantCulture), ["method"] = method, ["params"] = parameters.DeepClone() };

    /// <inheritdoc />
    protected override (string? Id, JsonElement Result, string? Error) Answer(JsonElement message)
    {
        if (message.TryGetProperty("method", out _) || !message.TryGetProperty("id", out JsonElement id))
        {
            return default;
        }

        return message.TryGetProperty("error", out JsonElement error)
            ? (id.GetRawText(), default, Text(error, "message") ?? "Codex refused a request.")
            : (id.GetRawText(), message.TryGetProperty("result", out JsonElement result) ? result : default, null);
    }
}
