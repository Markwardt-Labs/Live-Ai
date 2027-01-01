namespace Markwardt.LiveAi;

/// <summary>
/// Rewrites a JSON Schema the way strict structured output takes it, with every property required and no others allowed, which OpenAI demands and Anthropic accepts.
/// </summary>
internal interface IStrictSchema
{
    /// <summary>
    /// Writes a schema in its strict form, where a property that may be left out may be <see langword="null" />.
    /// </summary>
    /// <param name="schema">The schema, whose root is an object.</param>
    /// <remarks>
    /// The limits of numbers, texts and lists are refused by some providers, each others, so they are told in the description instead, and the library checks them.
    /// </remarks>
    /// <returns>The strict schema, or <see langword="null" /> when the schema has something strict mode does not take, so that it has to be asked for in the prompt.</returns>
    string? Format(JsonElement schema);
}

/// <inheritdoc />
internal sealed class StrictSchema : IStrictSchema
{
    private readonly (string Keyword, string Text)[] limits =
    [
        ("minimum", "at least {0}"),
        ("exclusiveMinimum", "more than {0}"),
        ("maximum", "at most {0}"),
        ("exclusiveMaximum", "less than {0}"),
        ("minLength", "at least {0} characters"),
        ("maxLength", "at most {0} characters"),
        ("minItems", "at least {0} entries"),
        ("maxItems", "at most {0} entries")
    ];

    /// <inheritdoc />
    public string? Format(JsonElement schema)
    {
        if (Refused(schema))
        {
            return null;
        }

        JsonNode node = JsonNode.Parse(schema.GetRawText())!;
        Strict(node.AsObject());
        return node.ToJsonString();
    }

    private void Strict(JsonObject schema)
    {
        foreach ((string key, JsonNode? value) in schema.ToList())
        {
            switch (value)
            {
                case JsonObject map when key is "properties" or "$defs" or "definitions" or "patternProperties":
                    foreach (JsonObject child in map.Select(entry => entry.Value).OfType<JsonObject>())
                    {
                        Strict(child);
                    }

                    break;
                case JsonObject child:
                    Strict(child);
                    break;
                case JsonArray children:
                    foreach (JsonObject child in children.OfType<JsonObject>())
                    {
                        Strict(child);
                    }

                    break;
            }
        }

        // Every property has to be given, so there is nothing a default would stand for, and the keyword is refused.
        schema.Remove("default");

        Tell(schema);

        // Nothing may stand beside a reference.
        if (schema["$ref"] is not null)
        {
            schema.Remove("description");
        }

        if (schema["properties"] is JsonObject properties)
        {
            HashSet<string> required = schema["required"] is JsonArray names ? [.. names.Select(name => name!.GetValue<string>())] : [];

            // Every property has to be listed as required, so one that may be left out is given null to say so.
            foreach ((string name, JsonNode? property) in properties.ToList())
            {
                if (!required.Contains(name) && property is JsonObject optional)
                {
                    Nullable(properties, name, optional);
                }
            }

            schema["additionalProperties"] = false;
            schema["required"] = new JsonArray(properties.Select(entry => (JsonNode?)JsonValue.Create(entry.Key)).ToArray());
        }
    }

    private void Tell(JsonObject schema)
    {
        List<string> told = [];

        foreach ((string keyword, string text) in limits)
        {
            if (schema[keyword] is JsonValue limit)
            {
                told.Add(string.Format(CultureInfo.InvariantCulture, text, limit.ToJsonString()));
                schema.Remove(keyword);
            }
        }

        if (told.Count > 0)
        {
            string? description = schema["description"]?.GetValue<string>();
            schema["description"] = $"{(description is null ? string.Empty : $"{description} ")}({string.Join(", ", told)})";
        }
    }

    // Changes a property in place where it can, so that a $ref to something inside it still leads there.
    private void Nullable(JsonObject properties, string name, JsonObject property)
    {
        if (property["anyOf"] is JsonArray alternatives)
        {
            alternatives.Add((JsonNode)new JsonObject { ["type"] = "null" });
            return;
        }

        if (property["$ref"] is not null || property["const"] is not null)
        {
            properties.Remove(name);
            properties[name] = new JsonObject { ["anyOf"] = new JsonArray(property, new JsonObject { ["type"] = "null" }) };
            return;
        }

        if (property["type"] is JsonValue kind && kind.GetValue<string>() is var type && type != "null")
        {
            property["type"] = new JsonArray(type, "null");
        }
        else if (property["type"] is JsonArray types && !types.Any(entry => entry!.GetValue<string>() == "null"))
        {
            types.Add((JsonNode)"null");
        }

        if (property["enum"] is JsonArray choices && !choices.Any(choice => choice is null))
        {
            choices.Add(null);
        }
    }

    // What OpenAI's strict structured output does not take, such as a dictionary or an object whose properties are not known.
    private bool Refused(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        if (((string[])["oneOf", "allOf", "not", "patternProperties", "prefixItems", "if", "dependentSchemas", "dependentRequired"]).Any(keyword => schema.TryGetProperty(keyword, out _)) || (schema.TryGetProperty("additionalProperties", out JsonElement additional) && additional.ValueKind != JsonValueKind.False))
        {
            return true;
        }

        string[] types = !schema.TryGetProperty("type", out JsonElement type) ? [] : type.ValueKind == JsonValueKind.Array ? [.. type.EnumerateArray().Select(entry => entry.GetString()!)] : [type.GetString()!];
        bool declares = schema.TryGetProperty("properties", out JsonElement properties);
        bool listed = schema.TryGetProperty("items", out JsonElement items);
        bool alternatives = schema.TryGetProperty("anyOf", out JsonElement any);

        if ((types.Length == 0 && !alternatives && !schema.TryGetProperty("$ref", out _) && !schema.TryGetProperty("enum", out _) && !schema.TryGetProperty("const", out _)) || (types.Contains("object") && !declares && !schema.TryGetProperty("additionalProperties", out _)) || (types.Contains("array") && (!listed || items.ValueKind != JsonValueKind.Object)))
        {
            return true;
        }

        IEnumerable<JsonElement> children = listed ? [items] : [];

        foreach (string keyword in (string[])["properties", "$defs", "definitions"])
        {
            if (schema.TryGetProperty(keyword, out JsonElement map) && map.ValueKind == JsonValueKind.Object)
            {
                children = children.Concat(map.EnumerateObject().Select(member => member.Value));
            }
        }

        return children.Concat(alternatives ? any.EnumerateArray() : []).Any(Refused);
    }
}
