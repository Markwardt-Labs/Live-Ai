namespace Markwardt.LiveAi.Tests;

/// <summary>
/// What passed between the library and a tool during one scenario, and what the library made of it, kept as one JSON object per line.
/// </summary>
internal sealed class Transcript
{
    public JsonObject Header { get; init; } = [];

    public List<string> Arguments { get; init; } = [];

    /// <summary>
    /// Gets the messages in the order they passed, each as whether the library sent it and what it said.
    /// </summary>
    public List<(bool Sent, JsonNode Message)> Messages { get; init; } = [];

    public List<JsonNode> Events { get; init; } = [];

    public static async Task<Transcript> Load(string path)
    {
        Transcript transcript = new();

        foreach (string line in await File.ReadAllLinesAsync(path))
        {
            (string kind, JsonNode? value) = JsonNode.Parse(line)!.AsObject().Single();

            switch (kind)
            {
                case "header":
                    foreach ((string name, JsonNode? item) in value!.AsObject())
                    {
                        transcript.Header[name] = item?.DeepClone();
                    }

                    break;
                case "start":
                    transcript.Arguments.AddRange(value!.AsArray().Select(argument => argument!.GetValue<string>()));
                    break;
                case "sent" or "received":
                    transcript.Messages.Add((kind == "sent", value!.DeepClone()));
                    break;
                case "event":
                    transcript.Events.Add(value!.DeepClone());
                    break;
            }
        }

        return transcript;
    }

    public async Task Save(string path)
    {
        IEnumerable<JsonObject> lines =
        [
            new JsonObject { ["header"] = Header.DeepClone() },
            new JsonObject { ["start"] = new JsonArray([.. Arguments.Select(argument => (JsonNode?)JsonValue.Create(argument))]) },
            .. Messages.Select(message => new JsonObject { [message.Sent ? "sent" : "received"] = message.Message.DeepClone() }),
            .. Events.Select(happened => new JsonObject { ["event"] = happened.DeepClone() })
        ];

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllLinesAsync(path, lines.Select(line => line.ToJsonString()));
    }

    /// <summary>
    /// Gets a line as it is written to a tool or read from it.
    /// </summary>
    public static string Line(JsonNode message)
        => message is JsonValue value && value.TryGetValue(out string? text) ? text : message.ToJsonString();
}
