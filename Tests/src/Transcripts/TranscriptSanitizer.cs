namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Takes out of a transcript what belongs to the computer or the account it was made with: paths, identifiers, names and account details. What it puts in their place it leaves as it is when it meets it again, so that a replay can be compared with a recording.
/// </summary>
internal sealed class TranscriptSanitizer
{
    private readonly List<(string Found, string Put)> texts = [];

    private readonly Dictionary<string, string> ids = [];

    // Names of values that say who or where, or that list what a person has set up.
    private readonly HashSet<string> removed = new(StringComparer.OrdinalIgnoreCase)
    {
        "account", "accountId", "account_id", "apiKeySource", "Authorization", "login", "quotaSnapshots", "codexHome", "credits", "email", "encrypted_content", "installationId", "memory_paths", "messaging_socket_path", "organization", "organizationId", "organizationName", "orgId", "planType", "plan_type", "plugins", "projectID", "signature", "skills", "slash_commands", "agents", "subscriptionType", "userAgent", "userId", "user_id"
    };

    private readonly Regex uuid = new("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.CultureInvariant);

    private readonly Regex prefixed = new("(?<![A-Za-z0-9])(?<prefix>[a-z]{2,8})_(?=[A-Za-z]*[0-9])[A-Za-z0-9]{10,}(?![A-Za-z0-9])", RegexOptions.CultureInvariant);

    private readonly Regex hex = new("(?<![A-Za-z0-9-])[0-9a-f]{24,}(?![A-Za-z0-9])", RegexOptions.CultureInvariant);

    private readonly Regex port = new(@"(127\.0\.0\.1|localhost|local)([:-])\d+", RegexOptions.CultureInvariant);

    private readonly Regex time = new(@"\d{4}-\d\d-\d\dT\d\d[:-]\d\d[:-]\d\d(\.\d+)?(Z|[+-]\d\d:\d\d)?", RegexOptions.CultureInvariant);

    private readonly Regex email = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant);

    private readonly Regex runtime = new(@"/run/user/\d+", RegexOptions.CultureInvariant);

    public TranscriptSanitizer(string folder, string? tool = null)
    {
        if (tool is not null)
        {
            Add(tool, "/tool");
            Add(Regex.Replace(tool, "[^a-zA-Z0-9]", "-"), "-tool");
        }

        string home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        Add(folder, "/recorded");
        Add(Regex.Replace(folder, "[^a-zA-Z0-9]", "-"), "-recorded");
        Add(home, "/home/user");
        Add(Regex.Replace(home, "[^a-zA-Z0-9]", "-"), "-home-user");
        Add(System.Environment.UserName, "user");
        Add(System.Environment.MachineName, "host");
    }

    public string Text(string text)
    {
        text = texts.Aggregate(text, (current, pair) => current.Replace(pair.Found, pair.Put, StringComparison.Ordinal));
        text = uuid.Replace(text, match => match.Value.StartsWith("00000000-0000-4000-8000-", StringComparison.Ordinal) ? match.Value : Placeholder(match.Value, number => $"00000000-0000-4000-8000-{number:D12}"));
        text = prefixed.Replace(text, match => Placeholder(match.Value, number => $"{match.Groups["prefix"].Value}_id{number}"));
        text = hex.Replace(text, match => Placeholder(match.Value, number => $"hex-{number}"));
        text = runtime.Replace(text, "/run/user/0");
        text = port.Replace(text, "${1}${2}1");
        text = time.Replace(text, "2000-01-01T00:00:00Z");
        return email.Replace(text, "someone@example.com");
    }

    public JsonNode? Clean(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject map:
                JsonObject cleaned = [];

                foreach ((string name, JsonNode? value) in map)
                {
                    cleaned[Text(name)] = removed.Contains(name) ? Emptied(value) : name is "utilization" or "usedPercent" && value is JsonValue ? 0.5 : Clean(value);
                }

                return cleaned;
            case JsonArray list:
                return new JsonArray([.. list.Select(Clean)]);
            case JsonValue value when value.TryGetValue(out string? text):
                return JsonValue.Create(Text(text));
            default:
                return node?.DeepClone();
        }
    }

    /// <summary>
    /// Cleans one line of a tool, which is kept as JSON when it is that.
    /// </summary>
    public JsonNode Line(string line)
    {
        try
        {
            if (JsonNode.Parse(line) is JsonObject map)
            {
                // The answers of a server hold their JSON as text.
                if (map["body"] is JsonValue body && body.TryGetValue(out string? text) && text.Length > 0 && text[0] is '{' or '[')
                {
                    map["body"] = JsonNode.Parse(text);
                }

                return Clean(map)!;
            }
        }
        catch (JsonException)
        {
        }

        return JsonValue.Create(Text(line))!;
    }

    private JsonNode? Emptied(JsonNode? value)
        => value switch
        {
            JsonArray => new JsonArray(),
            JsonObject => new JsonObject(),
            null => null,
            _ => JsonValue.Create("removed")
        };

    private void Add(string found, string put)
    {
        // A very short name would be found inside ordinary words.
        if (found.Length >= 3)
        {
            texts.Add((found, put));
        }
    }

    private string Placeholder(string found, Func<int, string> make)
    {
        if (!ids.TryGetValue(found, out string? put))
        {
            ids[found] = put = make(ids.Count + 1);
        }

        return put;
    }
}
