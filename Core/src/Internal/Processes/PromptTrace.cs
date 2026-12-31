namespace Markwardt.LiveAi;

/// <summary>
/// Sees every message that passes between the library and the process of a tool that holds a conversation.
/// </summary>
internal interface IPromptTrace
{
    /// <summary>
    /// Reports a message the library is about to send to the tool.
    /// </summary>
    /// <param name="message">The line written to the tool. A request to a tool's HTTP server is given as an object with <c>method</c>, <c>path</c> and <c>body</c>.</param>
    void Sent(string message);

    /// <summary>
    /// Reports a message the library read from the tool.
    /// </summary>
    /// <param name="message">The line the tool wrote. An answer of a tool's HTTP server is given as an object with <c>status</c> and <c>body</c>, and an event of its stream as an object with <c>event</c>.</param>
    void Received(string message);
}

/// <summary>
/// Logs the type and the size of each message at trace level, and never anything it holds.
/// </summary>
/// <param name="write">Logs one message: its direction, its type and its size in bytes.</param>
internal sealed class PromptTrace(Action<string, string, int> write) : IPromptTrace
{
    private readonly Regex name = new("^[A-Za-z0-9_./-]{1,64}$", RegexOptions.CultureInvariant);

    // The identifiers in a path of a server, which are the segments that hold a digit.
    private readonly Regex identifier = new("(?<=/)[^/]*[0-9][^/]*", RegexOptions.CultureInvariant);

    /// <inheritdoc />
    public void Sent(string message)
        => write("sent", Describe(message), Encoding.UTF8.GetByteCount(message));

    /// <inheritdoc />
    public void Received(string message)
        => write("received", Describe(message), Encoding.UTF8.GetByteCount(message));

    private string Describe(string message)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(message);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return "unknown";
            }

            if (Text(root, "type") is { } type)
            {
                JsonElement inner = root.TryGetProperty("request", out JsonElement request) ? request : root.TryGetProperty("response", out JsonElement response) ? response : root.TryGetProperty("event", out JsonElement happened) ? happened : root;
                string? detail = Text(root, "subtype") ?? (inner.ValueKind != JsonValueKind.Object ? null : Text(inner, "subtype") ?? Text(inner, "type"));
                return detail is null || detail == type ? type : $"{type}/{detail}";
            }

            if (root.TryGetProperty("path", out JsonElement path) && path.ValueKind == JsonValueKind.String)
            {
                string route = identifier.Replace(path.GetString()!.Split('?')[0], "{id}");
                return $"{Text(root, "method") ?? "request"} {(name.IsMatch(route.Replace("{id}", "id", StringComparison.Ordinal)) ? route : "unknown")}";
            }

            if (Text(root, "method") is { } method)
            {
                // An event of a session is told apart by its own type.
                if (root.TryGetProperty("params", out JsonElement parameters) && parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("event", out JsonElement reported) && reported.ValueKind == JsonValueKind.Object && Text(reported, "type") is { } kind)
                {
                    return $"{method}/{kind}";
                }

                return method;
            }

            if (root.TryGetProperty("status", out JsonElement status) && status.ValueKind == JsonValueKind.Number)
            {
                return $"response {status.GetRawText()}";
            }

            if (root.TryGetProperty("event", out JsonElement streamed) && streamed.ValueKind == JsonValueKind.Object)
            {
                return Text(streamed, "type") ?? "unknown";
            }

            return root.TryGetProperty("error", out _) ? "error" : root.TryGetProperty("result", out _) ? "response" : "unknown";
        }
        catch (JsonException)
        {
            return "unknown";
        }
    }

    // Only what looks like a name is logged, so that nothing a message says can end up in the log.
    private string? Text(JsonElement values, string property)
        => values.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && name.IsMatch(text) ? text : null;
}
