namespace Markwardt.LiveAi;

/// <summary>
/// Checks structured answers against a JSON Schema, for the keywords the library's schemas use: <c>type</c> (also a list), <c>properties</c>, <c>required</c>, <c>additionalProperties</c> (also a schema), <c>items</c>, <c>enum</c>, <c>const</c>, <c>anyOf</c>, <c>oneOf</c>, <c>allOf</c>, <c>not</c> and <c>$ref</c> within the schema. Other keywords, such as ranges, patterns and formats, are not checked.
/// </summary>
internal interface IPromptSchema
{
    /// <summary>
    /// Refuses a schema that an answer could not be checked against.
    /// </summary>
    /// <param name="schema">The schema.</param>
    /// <exception cref="ArgumentException">A <c>$ref</c> leads nowhere within the schema, or only back to itself.</exception>
    void Check(JsonElement schema);

    /// <summary>
    /// Reads an answer. A <c>null</c> for a property that may be left out and may not be <c>null</c> is left out first.
    /// </summary>
    /// <param name="schema">The schema, which passed <see cref="Check" />.</param>
    /// <param name="answer">What was answered, or <see langword="null" /> when nothing was.</param>
    /// <returns>The answer, changed only where such a <c>null</c> was taken out, and what is wrong with it, or <see langword="null" /> when nothing is.</returns>
    (string Answer, string? Problem) Read(JsonElement schema, string? answer);

    /// <summary>
    /// Takes a code fence or text around the JSON object of a reply away, for an AI that was only asked for JSON.
    /// </summary>
    /// <param name="reply">The reply.</param>
    /// <returns>The JSON object, or the reply as it is when it is JSON already or holds no object.</returns>
    string Bare(string reply);
}

/// <inheritdoc />
internal sealed class PromptSchema : IPromptSchema
{
    private readonly int reported = 5;

    private readonly string[] single = ["items", "additionalProperties", "not"];

    private readonly string[] lists = ["allOf", "anyOf", "oneOf", "prefixItems"];

    private readonly string[] maps = ["properties", "patternProperties", "$defs", "definitions"];

    /// <inheritdoc />
    public void Check(JsonElement schema)
    {
        HashSet<string> done = [];
        HashSet<string> walked = [];
        Queue<(string Pointer, JsonElement Node)> pending = new([("#", schema)]);

        while (pending.TryDequeue(out (string Pointer, JsonElement Node) next))
        {
            if (!walked.Add(next.Pointer) || next.Node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            Follow(schema, next.Pointer, next.Node, [], done);

            foreach ((string pointer, JsonElement child) in Children(next.Pointer, next.Node))
            {
                pending.Enqueue((pointer, child));
            }
        }
    }

    /// <inheritdoc />
    public (string Answer, string? Problem) Read(JsonElement schema, string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return (string.Empty, "There is no answer.");
        }

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(answer);
        }
        catch (JsonException exception)
        {
            return (answer, $"The answer is not JSON: {exception.Message}");
        }

        using (document)
        {
            JsonElement value = document.RootElement;
            JsonNode? node = JsonNode.Parse(answer);

            if (Prune(schema, [schema], node))
            {
                answer = node!.ToJsonString();
                value = JsonSerializer.SerializeToElement(node);
            }

            List<string> errors = [];
            Validate(schema, schema, value, "$", errors);
            return (answer, errors.Count == 0 ? null : string.Join('\n', errors.Take(reported)));
        }
    }

    /// <inheritdoc />
    public string Bare(string reply)
    {
        if (IsJson(reply))
        {
            return reply;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(reply);
        string? found = null;
        int start = Array.IndexOf(bytes, (byte)'{');

        while (start >= 0)
        {
            Utf8JsonReader reader = new(bytes.AsSpan(start), false, default);
            int next = start + 1;

            try
            {
                if (JsonElement.TryParseValue(ref reader, out JsonElement? value))
                {
                    next = start + (int)reader.BytesConsumed;
                    string text = value.Value.GetRawText();
                    found = found is null || text.Length > found.Length ? text : found;
                }
            }
            catch (JsonException)
            {
            }

            start = next < bytes.Length ? Array.IndexOf(bytes, (byte)'{', next) : -1;
        }

        return found ?? reply;
    }

    private bool IsJson(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private IEnumerable<(string Pointer, JsonElement Node)> Children(string pointer, JsonElement node)
    {
        foreach (JsonProperty keyword in node.EnumerateObject())
        {
            string at = $"{pointer}/{Escaped(keyword.Name)}";

            if (maps.Contains(keyword.Name) && keyword.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty member in keyword.Value.EnumerateObject())
                {
                    yield return ($"{at}/{Escaped(member.Name)}", member.Value);
                }
            }
            else if ((lists.Contains(keyword.Name) || keyword.Name == "items") && keyword.Value.ValueKind == JsonValueKind.Array)
            {
                foreach ((JsonElement member, int index) in keyword.Value.EnumerateArray().Select((member, index) => (member, index)))
                {
                    yield return ($"{at}/{index}", member);
                }
            }
            else if (single.Contains(keyword.Name))
            {
                yield return (at, keyword.Value);
            }
        }
    }

    // Goes along what applies to the same value, where coming back to a schema on the way would never end.
    private void Follow(JsonElement root, string pointer, JsonElement node, HashSet<string> way, HashSet<string> done)
    {
        if (node.ValueKind != JsonValueKind.Object || done.Contains(pointer))
        {
            return;
        }

        if (!way.Add(pointer))
        {
            throw new ArgumentException($"The schema cannot be checked: the $ref at {pointer} leads only back to itself.", "schema");
        }

        if (node.TryGetProperty("$ref", out JsonElement reference))
        {
            string target = reference.ValueKind == JsonValueKind.String ? reference.GetString()! : string.Empty;
            Follow(root, target, Resolve(root, target) ?? throw new ArgumentException($"The schema cannot be checked: the $ref '{target}' leads nowhere within it.", "schema"), way, done);
        }

        foreach ((string at, JsonElement child) in Children(pointer, node).Where(child => child.Pointer[(pointer.Length + 1)..].Split('/')[0] is "not" or "allOf" or "anyOf" or "oneOf"))
        {
            Follow(root, at, child, way, done);
        }

        way.Remove(pointer);
        done.Add(pointer);
    }

    private string Escaped(string name)
        => name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    private JsonElement? Resolve(JsonElement root, string reference)
    {
        if (reference != "#" && !reference.StartsWith("#/", StringComparison.Ordinal))
        {
            return null;
        }

        JsonElement node = root;

        foreach (string segment in reference.Split('/').Skip(1))
        {
            string name = Uri.UnescapeDataString(segment).Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);

            if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement member))
            {
                node = member;
            }
            else if (node.ValueKind == JsonValueKind.Array && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < node.GetArrayLength())
            {
                node = node[index];
            }
            else
            {
                return null;
            }
        }

        return node;
    }

    private void Validate(JsonElement root, JsonElement schema, JsonElement value, string path, List<string> errors)
    {
        if (schema.ValueKind == JsonValueKind.False)
        {
            errors.Add($"{path}: no value is allowed here.");
        }

        if (schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (schema.TryGetProperty("type", out JsonElement type))
        {
            string[] allowed = type.ValueKind == JsonValueKind.Array ? [.. type.EnumerateArray().Select(entry => entry.GetString()!)] : [type.GetString()!];

            if (!allowed.Any(name => Is(value, name)))
            {
                errors.Add($"{path}: has to be of type {string.Join(" or ", allowed)}.");
                return;
            }
        }

        if (schema.TryGetProperty("$ref", out JsonElement reference) && Resolve(root, reference.GetString()!) is { } target)
        {
            Validate(root, target, value, path, errors);
        }

        if (schema.TryGetProperty("const", out JsonElement only) && !JsonElement.DeepEquals(only, value))
        {
            errors.Add($"{path}: has to be {only.GetRawText()}.");
        }

        if (schema.TryGetProperty("enum", out JsonElement choices) && !choices.EnumerateArray().Any(choice => JsonElement.DeepEquals(choice, value)))
        {
            errors.Add($"{path}: has to be one of {string.Join(", ", choices.EnumerateArray().Select(choice => choice.GetRawText()))}.");
        }

        Combined(root, schema, value, path, errors);

        if (value.ValueKind == JsonValueKind.Object)
        {
            Members(root, schema, value, path, errors);
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            Elements(root, schema, value, path, errors);
        }
    }

    private void Combined(JsonElement root, JsonElement schema, JsonElement value, string path, List<string> errors)
    {
        if (schema.TryGetProperty("allOf", out JsonElement all))
        {
            foreach (JsonElement part in all.EnumerateArray())
            {
                Validate(root, part, value, path, errors);
            }
        }

        if (schema.TryGetProperty("anyOf", out JsonElement any))
        {
            List<List<string>> tried = [.. any.EnumerateArray().Select(part => Errors(root, part, value, path))];

            if (tried.Count > 0 && tried.All(found => found.Count > 0))
            {
                // What is wrong with the nearest of them says most about what was meant.
                errors.AddRange(tried.MinBy(found => found.Count)!);
            }
        }

        if (schema.TryGetProperty("oneOf", out JsonElement one))
        {
            List<List<string>> tried = [.. one.EnumerateArray().Select(part => Errors(root, part, value, path))];
            int fitting = tried.Count(found => found.Count == 0);

            if (fitting == 0 && tried.Count > 0)
            {
                errors.AddRange(tried.MinBy(found => found.Count)!);
            }
            else if (fitting > 1)
            {
                errors.Add($"{path}: fits more than one of the alternatives, of which exactly one is allowed.");
            }
        }

        if (schema.TryGetProperty("not", out JsonElement not) && Errors(root, not, value, path).Count == 0)
        {
            errors.Add($"{path}: is a value that is not allowed here.");
        }
    }

    private List<string> Errors(JsonElement root, JsonElement schema, JsonElement value, string path)
    {
        List<string> errors = [];
        Validate(root, schema, value, path, errors);
        return errors;
    }

    private void Members(JsonElement root, JsonElement schema, JsonElement value, string path, List<string> errors)
    {
        if (schema.TryGetProperty("required", out JsonElement required) && required.ValueKind == JsonValueKind.Array)
        {
            foreach (string name in required.EnumerateArray().Select(name => name.GetString()!).Where(name => !value.TryGetProperty(name, out _)))
            {
                errors.Add($"{path}: missing the property '{name}'.");
            }
        }

        bool declares = schema.TryGetProperty("properties", out JsonElement properties) && properties.ValueKind == JsonValueKind.Object;
        bool closes = schema.TryGetProperty("additionalProperties", out JsonElement additional) && !schema.TryGetProperty("patternProperties", out _);

        foreach (JsonProperty member in value.EnumerateObject())
        {
            string at = $"{path}.{member.Name}";

            if (declares && properties.TryGetProperty(member.Name, out JsonElement declared))
            {
                Validate(root, declared, member.Value, at, errors);
            }
            else if (closes && additional.ValueKind == JsonValueKind.False)
            {
                errors.Add($"{path}: the property '{member.Name}' is not allowed.");
            }
            else if (closes)
            {
                Validate(root, additional, member.Value, at, errors);
            }
        }
    }

    private void Elements(JsonElement root, JsonElement schema, JsonElement value, string path, List<string> errors)
    {
        JsonElement[] positions = schema.TryGetProperty("prefixItems", out JsonElement prefix) ? [.. prefix.EnumerateArray()] : [];
        bool typed = schema.TryGetProperty("items", out JsonElement items);

        if (typed && items.ValueKind == JsonValueKind.Array)
        {
            positions = [.. items.EnumerateArray()];
            typed = false;
        }

        foreach ((JsonElement element, int index) in value.EnumerateArray().Select((element, index) => (element, index)))
        {
            if (index < positions.Length)
            {
                Validate(root, positions[index], element, $"{path}[{index}]", errors);
            }
            else if (typed)
            {
                Validate(root, items, element, $"{path}[{index}]", errors);
            }
        }
    }

    private bool Is(JsonElement value, string type)
        => type switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String,
            "number" => value.ValueKind == JsonValueKind.Number,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsInteger(number),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "null" => value.ValueKind == JsonValueKind.Null,
            _ => true
        };

    // The schema itself and every schema that applies to the same value through it.
    private IEnumerable<JsonElement> Views(JsonElement root, JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        yield return schema;

        if (schema.TryGetProperty("$ref", out JsonElement reference) && Resolve(root, reference.GetString()!) is { } target)
        {
            foreach (JsonElement view in Views(root, target))
            {
                yield return view;
            }
        }

        foreach (string keyword in (string[])["allOf", "anyOf", "oneOf"])
        {
            if (schema.TryGetProperty(keyword, out JsonElement parts))
            {
                foreach (JsonElement view in parts.EnumerateArray().SelectMany(part => Views(root, part)))
                {
                    yield return view;
                }
            }
        }
    }

    private bool Prune(JsonElement root, IReadOnlyList<JsonElement> schemas, JsonNode? value)
    {
        List<JsonElement> views = [.. schemas.SelectMany(schema => Views(root, schema))];
        bool changed = false;

        if (value is JsonObject map)
        {
            foreach ((string name, JsonNode? member) in map.ToArray())
            {
                List<JsonElement> declared = [];

                foreach (JsonElement view in views)
                {
                    if (view.TryGetProperty("properties", out JsonElement properties) && properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(name, out JsonElement property))
                    {
                        declared.Add(property);
                    }
                }

                bool required = views.Any(view => view.TryGetProperty("required", out JsonElement names) && names.ValueKind == JsonValueKind.Array && names.EnumerateArray().Any(entry => entry.GetString() == name));

                if (member is null && !required && declared.Count > 0 && declared.All(property => Errors(root, property, JsonSerializer.SerializeToElement(member), name).Count > 0))
                {
                    map.Remove(name);
                    changed = true;
                }
                else if (declared.Count > 0)
                {
                    changed |= Prune(root, declared, member);
                }
            }
        }
        else if (value is JsonArray list)
        {
            List<JsonElement> items = [];

            foreach (JsonElement view in views)
            {
                if (view.TryGetProperty("items", out JsonElement item) && item.ValueKind == JsonValueKind.Object)
                {
                    items.Add(item);
                }
            }

            foreach (JsonNode? element in list)
            {
                changed |= items.Count > 0 && Prune(root, items, element);
            }
        }

        return changed;
    }
}
