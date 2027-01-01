namespace Markwardt.LiveAi;

/// <summary>
/// An <see cref="IToolDialog" /> with the control requests of <c>claude -p</c>.
/// </summary>
/// <param name="process">The started tool, whose streams are redirected.</param>
internal sealed class ClaudeDialog(Process process) : LineDialog("Claude Code", process)
{
    /// <inheritdoc />
    protected override JsonObject Frame(string id, string method, JsonObject parameters)
    {
        JsonObject request = new() { ["subtype"] = method };

        foreach ((string key, JsonNode? value) in parameters)
        {
            request[key] = value?.DeepClone();
        }

        return new JsonObject { ["type"] = "control_request", ["request_id"] = id, ["request"] = request };
    }

    /// <inheritdoc />
    protected override (string? Id, JsonElement Result, string? Error) Answer(JsonElement message)
    {
        if (Text(message, "type") != "control_response" || !message.TryGetProperty("response", out JsonElement response) || Text(response, "request_id") is not { } id)
        {
            return default;
        }

        return Text(response, "subtype") == "error"
            ? (id, default, Text(response, "error") ?? "Claude Code refused a request.")
            : (id, response.TryGetProperty("response", out JsonElement result) ? result : default, null);
    }
}
