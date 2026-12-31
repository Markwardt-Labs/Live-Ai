namespace Markwardt.LiveAi;

/// <summary>
/// The latest subscription limits Codex reported, by limit. The answer to a read holds all of them; an update during a turn can hold only some values of one, which are merged into what is known.
/// </summary>
internal interface ICodexWindows
{
    /// <summary>
    /// Takes the answer to a read of the limits, in place of what was known.
    /// </summary>
    /// <param name="result">The result of <c>account/rateLimits/read</c>.</param>
    /// <returns>Every window that is known.</returns>
    IReadOnlyList<PromptWindow> Replace(JsonElement result);

    /// <summary>
    /// Merges an update of one limit; a value it leaves out or gives as <c>null</c> stays as it was.
    /// </summary>
    /// <param name="limits">The <c>rateLimits</c> of <c>account/rateLimits/updated</c>.</param>
    /// <returns>Every window that is known.</returns>
    IReadOnlyList<PromptWindow> Update(JsonElement limits);

    /// <summary>
    /// Finds when the windows that are used up reset.
    /// </summary>
    /// <returns>The latest of the reset times of the windows known to be used up, or <see langword="null" /> for none.</returns>
    DateTimeOffset? ResetsAt();
}

/// <inheritdoc />
internal sealed class CodexWindows : ICodexWindows
{
    private readonly object gate = new();

    private readonly Dictionary<string, JsonObject> limits = [];

    private string main = "codex";

    /// <inheritdoc />
    public IReadOnlyList<PromptWindow> Replace(JsonElement result)
    {
        lock (gate)
        {
            limits.Clear();

            if (result.TryGetProperty("rateLimits", out JsonElement all) && all.ValueKind == JsonValueKind.Object)
            {
                main = Text(all, "limitId") ?? main;
                Merge(main, all);

                // The list by identifier holds every limit; the one the answer also gives by itself is that on all use.
                if (Text(all, "limitId") is not null && result.TryGetProperty("rateLimitsByLimitId", out JsonElement listed) && listed.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty entry in listed.EnumerateObject().Where(entry => entry.Value.ValueKind == JsonValueKind.Object && entry.Name != main && Text(entry.Value, "limitId") != main))
                    {
                        Merge(Text(entry.Value, "limitId") ?? entry.Name, entry.Value);
                    }
                }
            }

            return Windows();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<PromptWindow> Update(JsonElement limits)
    {
        lock (gate)
        {
            Merge(Text(limits, "limitId") ?? main, limits);
            return Windows();
        }
    }

    /// <inheritdoc />
    public DateTimeOffset? ResetsAt()
    {
        lock (gate)
        {
            return Windows().Where(window => window.Used >= 1).Max(window => (DateTimeOffset?)window.ResetsAt);
        }
    }

    private void Merge(string id, JsonElement update)
    {
        if (!limits.TryGetValue(id, out JsonObject? known))
        {
            limits[id] = known = [];
        }

        Merge(known, update);
    }

    private void Merge(JsonObject known, JsonElement update)
    {
        foreach (JsonProperty property in update.EnumerateObject().Where(property => property.Value.ValueKind != JsonValueKind.Null))
        {
            if (property.Value.ValueKind == JsonValueKind.Object && known[property.Name] is JsonObject inner)
            {
                Merge(inner, property.Value);
            }
            else
            {
                known[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            }
        }
    }

    private IReadOnlyList<PromptWindow> Windows()
    {
        DateTimeOffset readAt = DateTimeOffset.UtcNow;

        return [.. limits.OrderByDescending(entry => entry.Key == main).SelectMany(entry =>
        {
            JsonElement limit = JsonSerializer.SerializeToElement(entry.Value);
            return Windows(limit, readAt, entry.Key == main ? null : Text(limit, "limitName") ?? entry.Key);
        })];
    }

    private IEnumerable<PromptWindow> Windows(JsonElement limits, DateTimeOffset readAt, string? scope)
        => ((string[])["primary", "secondary"]).Select(name => Window(limits, name, readAt)).OfType<PromptWindow>()
            .Select(window => scope is null ? window : window with { Name = $"{window.Name} ({scope})", Scope = scope });

    private string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private PromptWindow? Window(JsonElement limits, string name, DateTimeOffset readAt)
    {
        if (!limits.TryGetProperty(name, out JsonElement window) || window.ValueKind != JsonValueKind.Object || !window.TryGetProperty("usedPercent", out JsonElement used) || !window.TryGetProperty("windowDurationMins", out JsonElement minutes) || !window.TryGetProperty("resetsAt", out JsonElement at) || used.ValueKind != JsonValueKind.Number || minutes.ValueKind != JsonValueKind.Number || at.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        TimeSpan length = TimeSpan.FromMinutes(minutes.GetDouble());
        return new PromptWindow { Name = Describe(length), Used = used.GetDouble() / 100, Length = length, ReadAt = readAt, ResetsAt = DateTimeOffset.FromUnixTimeSeconds(at.GetInt64()) };
    }

    private string Describe(TimeSpan length)
        => length.TotalDays == 7 ? "Week" : length.TotalDays == 30 ? "Month" : length.TotalDays == 1 ? "Day" : length.TotalDays % 1 == 0 ? $"{length.TotalDays} days" : length.TotalHours == 1 ? "Hour" : length.TotalHours % 1 == 0 ? $"{length.TotalHours} hours" : $"{length.TotalMinutes} minutes";
}
