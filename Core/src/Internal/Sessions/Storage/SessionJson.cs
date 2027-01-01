namespace Markwardt.LiveAi;

/// <summary>
/// Reads and writes the stored files of sessions.
/// </summary>
[JsonSerializable(typeof(PromptSessionLink))]
internal sealed partial class SessionJson : JsonSerializerContext
{
    /// <summary>
    /// Gets how stored sessions are written. Each enumeration names its converter, as one for all of them would need code made at run time.
    /// </summary>
    public static SessionJson Stored { get; } = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter<PromptProvider>(JsonNamingPolicy.CamelCase),
            new JsonStringEnumConverter<PromptCapability>(),
            new JsonStringEnumConverter<PromptDelegation>(),
            new JsonStringEnumConverter<PromptEffort>(),
            new JsonStringEnumConverter<PromptEnvironmentParts>(),
            new JsonStringEnumConverter<PromptStoredTaskState>(),
            new CompactGuidConverter()
        }
    });

    /// <summary>
    /// Writes a link.
    /// </summary>
    /// <param name="link">The link.</param>
    /// <returns>Its content.</returns>
    public JsonObject Write(PromptSessionLink link)
        => JsonSerializer.SerializeToNode(link, PromptSessionLink)!.AsObject();

    /// <summary>
    /// Reads a link. What the content lacks gets the value a new one has, which the generated code would not see to for properties that are only set when an object is made.
    /// </summary>
    /// <param name="content">The content, in which what is missing is filled in.</param>
    /// <returns>The link.</returns>
    /// <exception cref="JsonException">The content is not that of a link.</exception>
    public PromptSessionLink Read(JsonObject content)
    {
        Complete(content);
        return content.Deserialize(PromptSessionLink)!;
    }

    private void Complete(JsonObject content)
    {
        foreach (JsonObject helper in Entries(content, "helpers"))
        {
            Fill(helper, Example(new PromptHelper { Name = string.Empty, Description = string.Empty, Setup = new ClaudeSetup() }, PromptHelper));
            Complete(helper["setup"]);
        }

        foreach (JsonObject segment in Entries(content, "earlier").Concat(Entries(content, "retired")))
        {
            Fill(segment, Example(new PromptSegment { Provider = default }, PromptSegment));
            Complete(segment["setup"]);
        }

        Complete(content["options"]);
        Fill(content, Example(new PromptSessionLink { Id = default, LastLoaded = default, Provider = default, WorkingFolder = string.Empty }, PromptSessionLink));
    }

    private void Complete(JsonNode? setup)
    {
        if (setup is JsonObject given && given["tool"]?.GetValueKind() == JsonValueKind.String && given["tool"]!.GetValue<string>() == "local")
        {
            Fill(given, Example<PromptSetup>(new LocalSetup(), PromptSetup));
        }
    }

    private IEnumerable<JsonObject> Entries(JsonObject content, string name)
        => (content[name] as JsonArray)?.OfType<JsonObject>() ?? [];

    // Without what a file has to have, so that its lack is still an error.
    private JsonObject Example<T>(T value, JsonTypeInfo<T> type)
    {
        JsonObject example = JsonSerializer.SerializeToNode(value, type)!.AsObject();

        foreach (JsonPropertyInfo needed in type.Properties.Where(property => property.IsRequired))
        {
            example.Remove(needed.Name);
        }

        return example;
    }

    private void Fill(JsonObject content, JsonObject example)
    {
        foreach ((string name, JsonNode? value) in example)
        {
            string? given = content.Select(entry => entry.Key).FirstOrDefault(key => key.Equals(name, StringComparison.OrdinalIgnoreCase));

            if (given is null)
            {
                content[name] = value?.DeepClone();
            }
            else if (content[given] is JsonObject inner && value is JsonObject nested)
            {
                Fill(inner, nested);
            }
        }
    }
}
