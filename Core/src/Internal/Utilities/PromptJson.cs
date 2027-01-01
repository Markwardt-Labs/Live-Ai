namespace Markwardt.LiveAi;

/// <summary>
/// Turns .NET objects into prompts and the AI's structured answers back into .NET objects, always with the same serializer options: web defaults (camel case) with enums as strings and numbers only as JSON numbers, and with required constructor parameters and non-nullable annotations enforced, so an answer that leaves something out is an error instead of a default.
/// </summary>
internal static class PromptJson
{
    private static readonly string wrapperProperty = "value";

    private static readonly JsonSchemaExporterOptions exporter = new() { TreatNullObliviousAsNonNullable = true, TransformSchemaNode = Described };

    private static readonly ConditionalWeakTable<IJsonTypeInfoResolver, JsonSerializerOptions> generated = [];

    private static JsonSerializerOptions? reflected;

    /// <summary>
    /// Gets how a type is read and written by reflection.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <returns>The description of the type, with the library's options.</returns>
    [RequiresUnreferencedCode("The type is read and written by reflection, which trimming can remove members of. Give the JsonTypeInfo of the type instead.")]
    [RequiresDynamicCode("The type is read and written by code made at run time, which native AOT does not support. Give the JsonTypeInfo of the type instead.")]
    public static JsonTypeInfo<T> Reflected<T>()
        => (JsonTypeInfo<T>)Reflected(typeof(T));

    /// <summary>
    /// Gets how a type is read and written by reflection.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The description of the type, with the library's options.</returns>
    [RequiresUnreferencedCode("The type is read and written by reflection, which trimming can remove members of. Give the JsonTypeInfo of the type instead.")]
    [RequiresDynamicCode("The type is read and written by code made at run time, which native AOT does not support. Give the JsonTypeInfo of the type instead.")]
    public static JsonTypeInfo Reflected(Type type)
        => (reflected ??= Options(new DefaultJsonTypeInfoResolver())).GetTypeInfo(type);

    /// <summary>
    /// Gets how a type is read and written by generated code, in the same form as by reflection whatever the options it was generated with.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <param name="type">The description of the type as the application has it.</param>
    /// <returns>The description of the type, with the library's options.</returns>
    /// <exception cref="ArgumentException">The code was generated for writing only, or the description stands alone.</exception>
    public static JsonTypeInfo<T> Unified<T>(JsonTypeInfo<T> type)
    {
        ArgumentNullException.ThrowIfNull(type);

        try
        {
            return (type.Options.TypeInfoResolver ?? type.OriginatingResolver) is { } resolver ? (JsonTypeInfo<T>)generated.GetValue(resolver, Options).GetTypeInfo(typeof(T)) : type;
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            throw new ArgumentException($"{typeof(T)} cannot be read with what was generated for it: {exception.Message}", nameof(type), exception);
        }
    }

    /// <summary>
    /// Builds the JSON Schema of a type.
    /// </summary>
    /// <param name="type">The type of the structured output, from <see cref="Reflected{T}" /> or <see cref="Unified" />.</param>
    /// <returns>The schema, whose root is an object.</returns>
    /// <exception cref="ArgumentException"><paramref name="type" /> is not written as a JSON object.</exception>
    public static JsonElement Schema(JsonTypeInfo type)
    {
        JsonNode root = Root(type);

        if (!IsObject(root))
        {
            throw new ArgumentException($"{type.Type} is not written as a JSON object, which the AI tools require of structured output. Wrap it in a type that has a property for it.", nameof(type));
        }

        return Element(root);
    }

    /// <summary>
    /// Builds the JSON Schema the AI answers under for a type. A type that is not written as an object (a string, a number, an array, an enumeration) is answered in an object with one property, <c>value</c>, because the AI tools require an object at the root.
    /// </summary>
    /// <param name="type">The type of the structured output, from <see cref="Reflected{T}" /> or <see cref="Unified" />.</param>
    /// <returns>The schema, whose root is an object, and whether the answer is wrapped in an object with one property.</returns>
    public static (JsonElement Schema, bool Wrapped) Output(JsonTypeInfo type)
    {
        JsonNode root = Root(type);

        if (IsObject(root))
        {
            return (Element(root), false);
        }

        // What the schema of the type refers to within itself is now one level down.
        Moved(root, $"#/properties/{wrapperProperty}");

        JsonObject wrapper = new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { [wrapperProperty] = root },
            ["required"] = new JsonArray(wrapperProperty),
            ["additionalProperties"] = false
        };

        return (Element(wrapper), true);
    }

    /// <summary>
    /// Names the properties of an answer the way the schema of <see cref="Output" /> has them.
    /// </summary>
    /// <param name="allowed">The values allowed for properties, by their path in the type itself.</param>
    /// <param name="wrapped">Whether the answer is in an object with one property.</param>
    /// <returns>The values by the path in the schema, or <see langword="null" /> when none were given.</returns>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>>? Placed(IReadOnlyDictionary<string, IReadOnlyList<string>>? allowed, bool wrapped)
        => wrapped ? allowed?.ToDictionary(entry => entry.Key.Length == 0 ? wrapperProperty : $"{wrapperProperty}.{entry.Key}", entry => entry.Value) : allowed;

    /// <summary>
    /// Reads a node as an element that stands on its own.
    /// </summary>
    /// <param name="node">The node, where <see langword="null" /> is the JSON <c>null</c>.</param>
    /// <returns>The element.</returns>
    public static JsonElement Element(JsonNode? node)
        => JsonElement.Parse(node?.ToJsonString() ?? "null");

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "An enumeration is only met through the description of its type, which holds the code of its converter.")]
    private static JsonSerializerOptions Options(IJsonTypeInfoResolver resolver)
        => new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() }, NumberHandling = JsonNumberHandling.Strict, RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, TypeInfoResolver = resolver };

    private static void Moved(JsonNode? schema, string under)
    {
        if (schema is JsonObject map)
        {
            foreach ((string name, JsonNode? member) in map.ToArray())
            {
                if (name == "$ref" && member is JsonValue value && value.TryGetValue(out string? target) && target.StartsWith('#'))
                {
                    map[name] = under + target[1..];
                }
                else
                {
                    Moved(member, under);
                }
            }
        }
        else if (schema is JsonArray list)
        {
            foreach (JsonNode? member in list)
            {
                Moved(member, under);
            }
        }
    }

    private static JsonNode Root(JsonTypeInfo type)
    {
        JsonNode schema = type.GetJsonSchemaAsNode(exporter);

        if (schema is JsonObject root && root["type"] is JsonArray types && types.Select(entry => entry?.GetValue<string>()).Where(name => name != "null").ToList() is [string only])
        {
            root["type"] = only;
        }

        return Written(schema);
    }

    // What a property or a constructor parameter says counts more for its place than what its type says.
    private static JsonNode Described(JsonSchemaExporterContext context, JsonNode schema)
    {
        ICustomAttributeProvider?[] places = [context.PropertyInfo?.AttributeProvider, context.PropertyInfo?.AssociatedParameter?.AttributeProvider, Nullable.GetUnderlyingType(context.TypeInfo.Type) ?? context.TypeInfo.Type];
        Attribute[] attributes = [.. places.OfType<ICustomAttributeProvider>().SelectMany(place => place.GetCustomAttributes(true)).OfType<Attribute>()];
        string? text = attributes.OfType<DescriptionAttribute>().Select(description => description.Description).FirstOrDefault(description => description.Length > 0);
        List<(string Keyword, JsonNode Value)> limits = context.PropertyInfo is null ? [] : [.. Limits(attributes, schema, context.TypeInfo.Type)];
        object?[]? allowed = context.PropertyInfo is null ? null : attributes.OfType<AllowedValuesAttribute>().FirstOrDefault()?.Values;

        if (text is null && limits.Count == 0 && allowed is null)
        {
            return schema;
        }

        JsonObject described = Written(schema).AsObject();

        foreach ((string keyword, JsonNode value) in limits)
        {
            described[keyword] = value;
        }

        if (allowed is not null)
        {
            JsonObject limited = described["items"] as JsonObject ?? described;
            bool isNullable = limited["type"] is JsonArray types && types.Any(type => type?.GetValue<string>() == "null");
            limited["enum"] = new JsonArray([.. allowed.Concat(isNullable ? [null] : []).Distinct().Select(value => Allowed(value, context.TypeInfo.Options))]);
        }

        if (text is not null)
        {
            described.Remove("description");
            described.Insert(0, "description", text);
        }

        return described;
    }

    // What an attribute can hold is a constant.
    private static JsonNode? Allowed(object? value, JsonSerializerOptions options)
        => value switch
        {
            null => null,
            string or char => value.ToString(),
            bool isTrue => isTrue,
            Enum => JsonSerializer.SerializeToNode(value, options.GetTypeInfo(value.GetType())),
            _ => Number(value)
        };

    private static IEnumerable<(string Keyword, JsonNode Value)> Limits(IReadOnlyList<Attribute> attributes, JsonNode schema, Type type)
    {
        JsonNode? kind = (schema as JsonObject)?["type"];
        string?[] kinds = kind is JsonArray list ? [.. list.Select(entry => entry?.GetValue<string>())] : [kind?.GetValue<string>()];
        string? unit = kinds.Contains("array") ? "Items" : kinds.Contains("string") && type != typeof(byte[]) ? "Length" : null;

        foreach (Attribute attribute in attributes)
        {
            (int? least, int? most) = attribute switch
            {
                LengthAttribute length => (length.MinimumLength, length.MaximumLength),
                StringLengthAttribute length => (length.MinimumLength > 0 ? length.MinimumLength : null, length.MaximumLength),
                MinLengthAttribute length => (length.Length, null),
                MaxLengthAttribute length => (null, length.Length < 0 ? null : length.Length),
                _ => ((int?)null, (int?)null)
            };

            if (unit is not null && least is { } shortest)
            {
                yield return ($"min{unit}", shortest);
            }

            if (unit is not null && most is { } longest)
            {
                yield return ($"max{unit}", longest);
            }

            if (attribute is RangeAttribute range && (kinds.Contains("number") || kinds.Contains("integer")))
            {
                yield return (range.MinimumIsExclusive ? "exclusiveMinimum" : "minimum", Number(range.Minimum));
                yield return (range.MaximumIsExclusive ? "exclusiveMaximum" : "maximum", Number(range.Maximum));
            }
        }
    }

    private static JsonNode Number(object limit)
        => limit switch
        {
            int whole => whole,
            double number => number,
            _ => decimal.Parse(Convert.ToString(limit, CultureInfo.InvariantCulture)!, NumberStyles.Float, CultureInfo.InvariantCulture)
        };

    private static JsonNode Written(JsonNode schema)
    {
        if (schema is JsonValue { } value && value.TryGetValue(out bool allowed))
        {
            return allowed ? new JsonObject() : new JsonObject { ["not"] = new JsonObject() };
        }

        if (schema is not JsonObject root)
        {
            return schema;
        }

        foreach (string keyword in (string[])["properties", "patternProperties", "$defs", "definitions", "dependentSchemas"])
        {
            if (root[keyword] is JsonObject map)
            {
                foreach ((string name, JsonNode? member) in map.ToArray())
                {
                    if (member is not null && Written(member) is { } replaced && !ReferenceEquals(replaced, member))
                    {
                        map[name] = replaced;
                    }
                }
            }
        }

        foreach (string keyword in (string[])["items", "not", "contains", "propertyNames", "if", "then", "else"])
        {
            if (root[keyword] is JsonNode single && Written(single) is { } replaced && !ReferenceEquals(replaced, single))
            {
                root[keyword] = replaced;
            }
        }

        foreach (string keyword in (string[])["allOf", "anyOf", "oneOf", "prefixItems"])
        {
            if (root[keyword] is JsonArray list)
            {
                for (int index = 0; index < list.Count; index++)
                {
                    if (list[index] is { } member && Written(member) is { } replaced && !ReferenceEquals(replaced, member))
                    {
                        list[index] = replaced;
                    }
                }
            }
        }

        return root;
    }

    private static bool IsObject(JsonNode schema)
        => schema is JsonObject { } root && root["type"] is JsonValue kind && kind.TryGetValue(out string? name) && name == "object";

    /// <summary>
    /// Writes an input object as the text of a prompt.
    /// </summary>
    /// <param name="input">The input: a string, which is the text itself, or an object, which is written with its own runtime type.</param>
    /// <returns>The text.</returns>
    [RequiresUnreferencedCode("The type is read and written by reflection, which trimming can remove members of. Give the JsonTypeInfo of the type instead.")]
    [RequiresDynamicCode("The type is read and written by code made at run time, which native AOT does not support. Give the JsonTypeInfo of the type instead.")]
    public static string Serialize(object input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input is string text ? text : JsonSerializer.Serialize(input, Reflected(input.GetType()));
    }

    /// <summary>
    /// Writes an input object as the text of a prompt.
    /// </summary>
    /// <typeparam name="TInput">The type of the input.</typeparam>
    /// <param name="input">The input: a string, which is the text itself, or an object.</param>
    /// <param name="type">How the type is written.</param>
    /// <returns>The text.</returns>
    public static string Serialize<TInput>(TInput input, JsonTypeInfo<TInput> type)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input is string text ? text : JsonSerializer.Serialize(input, Unified(type));
    }

    /// <summary>
    /// Reads the last message as the structured output, unwrapping it first when it was asked for in an object with one property.
    /// </summary>
    /// <typeparam name="TOutput">The type of the structured output.</typeparam>
    /// <param name="messages">The messages the AI wrote; the last one is the answer.</param>
    /// <param name="wrapped">Whether the answer is in an object with one property (see <see cref="Output" />).</param>
    /// <param name="type">How the type is read, from <see cref="Reflected{T}" /> or <see cref="Unified" />.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="PromptException">There is no answer, or it is not JSON of the requested type.</exception>
    public static TOutput Deserialize<TOutput>(IReadOnlyList<string> messages, bool wrapped, JsonTypeInfo<TOutput> type)
    {
        if (messages.Count == 0)
        {
            throw PromptException.BadOutput("The AI wrote no structured output.");
        }

        string output = messages[^1];

        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            JsonElement value = document.RootElement;

            if (wrapped && (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(wrapperProperty, out value)))
            {
                throw PromptException.BadOutput($"The AI's structured output has no '{wrapperProperty}' property.", output);
            }

            return value.Deserialize(type) ?? throw PromptException.BadOutput("The AI's structured output is null.", output);
        }
        catch (JsonException exception)
        {
            throw PromptException.BadOutput($"The AI's structured output is not a valid {typeof(TOutput)}: {exception.Message}", output, exception);
        }
    }
}
