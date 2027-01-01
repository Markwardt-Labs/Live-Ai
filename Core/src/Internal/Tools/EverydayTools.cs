namespace Markwardt.LiveAi;

/// <summary>
/// Builds the small tools of every day: asking the user, telling the time and finding tools.
/// </summary>
internal interface IEverydayTools
{
    /// <summary>
    /// Builds the tool that puts a question to the user.
    /// </summary>
    /// <param name="ask">Gets the user's reply to a question.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateAsk(PromptAsker ask);

    /// <summary>
    /// Builds the tool that tells the current date and time.
    /// </summary>
    /// <returns>The tool.</returns>
    PromptTool CreateTime();

    /// <summary>
    /// Builds the tool that finds out which tools the AI has.
    /// </summary>
    /// <param name="tools">Gives the tools the AI is offered at the moment the tool is called.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateToolSearch(Func<IReadOnlyList<PromptTool>> tools);
}

/// <inheritdoc />
/// <param name="time">The clock the time is told from, or <see langword="null" /> for the system's.</param>
internal sealed class EverydayTools(TimeProvider? time = null) : IEverydayTools
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private readonly int toolSearchDefaultResults = 5;

    private readonly int toolSearchMaxResults = 15;

    /// <inheritdoc />
    public PromptTool CreateAsk(PromptAsker ask)
        => PromptTool.Library(ToolJson.Default.AskInput, LibraryToolNames.Ask, "Asks the user a question and returns their reply. Use it when you need information, a choice or a confirmation that only the user can give and you cannot find out yourself. Ask one clear, self-contained question at a time; the user cannot see your other messages. When there are known answers, give them as options: the user then chooses exactly one (any number with allows_multiple), or answers in their own words unless allows_other is false. The call waits until the user has answered.", (input, cancellation) => AskUser(ask, input, cancellation));

    /// <inheritdoc />
    public PromptTool CreateTime()
        => PromptTool.Library(ToolJson.Default.TimeInput, LibraryToolNames.Time, "Tells the current date and time, which you cannot know otherwise. Without time_zone it answers in UTC and in this machine's time zone; give time_zone (such as 'America/Chicago' or 'Europe/Paris') to get the time somewhere else.", (input, _) => Task.FromResult(CurrentTime(input)));

    /// <inheritdoc />
    public PromptTool CreateToolSearch(Func<IReadOnlyList<PromptTool>> tools)
        => PromptTool.Library(ToolJson.Default.ToolSearchInput, LibraryToolNames.ToolSearch, "Finds out which tools you have and how to call them. Give words to look for in the names and descriptions of your tools, and it returns the best matches with their descriptions and input schemas; give nothing to get a list of all their names. It covers the tools of this library (files, shell, web, your own tools), not those of other MCP servers.", (input, _) => Task.FromResult(SearchTools(tools(), input)));

    private async Task<string> AskUser(PromptAsker ask, AskInput input, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Question, nameof(input));
        List<AskOption> offered = input.Options ?? [];

        if (offered.Any(option => option is null || string.IsNullOrWhiteSpace(option.Label)) || offered.Select(option => option.Label).Distinct(StringComparer.Ordinal).Count() != offered.Count)
        {
            throw new ArgumentException("Every option needs a label of its own.", nameof(input));
        }

        PromptQuestion question = new()
        {
            Text = input.Question,
            Header = string.IsNullOrWhiteSpace(input.Header) ? null : input.Header,
            Options = [.. offered.Select(option => new PromptQuestionOption { Label = option.Label!, Description = option.Description })],
            AllowsMultiple = offered.Count > 0 && input.AllowsMultiple == true,
            AllowsOther = offered.Count == 0 || input.AllowsOther != false
        };

        PromptAnswer answer = await ask(question, cancellation) ?? new PromptAnswer();
        return Describe(question, answer);
    }

    private string Describe(PromptQuestion question, PromptAnswer answer)
    {
        IReadOnlyList<string> choices = answer.Choices ?? [];
        string? other = string.IsNullOrEmpty(answer.Other) ? null : answer.Other;
        int given = choices.Count + (other is null ? 0 : 1);
        string? fault = choices.FirstOrDefault(choice => !question.Options.Any(option => option.Label == choice)) is { } unknown ? $"'{unknown}' is not one of the options"
            : choices.Distinct(StringComparer.Ordinal).Count() != choices.Count ? "an option was chosen twice"
            : other is not null && !question.AllowsOther ? "an answer in other words is not allowed"
            : question.Options.Count > 0 && !question.AllowsMultiple && given != 1 ? "exactly one answer was needed"
            : null;

        if (fault is not null)
        {
            throw new InvalidOperationException($"The application's answer does not fit the question: {fault}.");
        }

        if (question.Options.Count == 0)
        {
            return other ?? string.Empty;
        }

        JsonObject reply = new() { ["chosen"] = new JsonArray([.. choices.Select(choice => (JsonNode?)JsonValue.Create(choice))]) };

        if (other is not null)
        {
            reply["other"] = other;
        }

        return reply.ToJsonString();
    }

    private string CurrentTime(TimeInput input)
    {
        DateTimeOffset utc = clock.GetUtcNow();
        TimeZoneInfo zone;

        if (string.IsNullOrWhiteSpace(input.TimeZone))
        {
            zone = clock.LocalTimeZone;
        }
        else
        {
            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(input.TimeZone.Trim());
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                throw new InvalidOperationException($"'{input.TimeZone}' is not a time zone this machine knows; give a name such as 'America/Chicago' or 'UTC'.");
            }
        }

        DateTimeOffset local = TimeZoneInfo.ConvertTime(utc, zone);
        string here = $"{local.ToString("dddd yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)} ({zone.Id})";
        return string.IsNullOrWhiteSpace(input.TimeZone) ? $"UTC: {utc.ToString("dddd yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}\nLocal: {here}" : here;
    }

    private string SearchTools(IReadOnlyList<PromptTool> tools, ToolSearchInput input)
    {
        string query = (input.Query ?? string.Empty).Trim();

        if (query.Length == 0)
        {
            return $"{tools.Count} tools:\n{string.Join('\n', tools.Select(tool => $"- {tool.Name}"))}";
        }

        string[] words = query.ToLowerInvariant().Split([' ', '_', '-', ',', '.'], StringSplitOptions.RemoveEmptyEntries);
        int count = Math.Clamp(input.MaxResults ?? toolSearchDefaultResults, 1, toolSearchMaxResults);

        PromptTool[] found = [.. tools
            .Select(tool => (Tool: tool, Score: tool.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ? 100 : words.Sum(word => (tool.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ? 3 : 0) + (tool.Description.Contains(word, StringComparison.OrdinalIgnoreCase) ? 1 : 0))))
            .Where(match => match.Score > 0)
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Tool.Name, StringComparer.Ordinal)
            .Take(count)
            .Select(match => match.Tool)];

        return found.Length == 0
            ? $"No tool matches '{query}'. Call this tool without words to list all {tools.Count} tool names."
            : string.Join("\n\n", found.Select(tool => $"{tool.Name}: {tool.Description.Shortened(600)}\ninput schema: {tool.InputSchema.GetRawText()}"));
    }

    /// <summary>
    /// The arguments of the tool that asks the user a question.
    /// </summary>
    /// <param name="Question">The question to put to the user.</param>
    /// <param name="Header">A short title for the question, or <see langword="null" />.</param>
    /// <param name="Options">The answers to choose from, or <see langword="null" /> for an answer in the user's own words.</param>
    /// <param name="AllowsMultiple">Whether any number of the options may be chosen.</param>
    /// <param name="AllowsOther">Whether the user may answer in their own words instead, which is so unless it is <see langword="false" />.</param>
    internal sealed record AskInput(string Question, string? Header = null, List<AskOption>? Options = null, [property: JsonPropertyName("allows_multiple")] bool? AllowsMultiple = null, [property: JsonPropertyName("allows_other")] bool? AllowsOther = null);

    /// <summary>
    /// One answer the AI offers the user.
    /// </summary>
    /// <param name="Label">The answer.</param>
    /// <param name="Description">What it means, or <see langword="null" />.</param>
    internal sealed record AskOption(string Label, string? Description = null);

    /// <summary>
    /// The arguments of the tool that tells the time.
    /// </summary>
    /// <param name="TimeZone">The name of a time zone, or <see langword="null" /> for UTC and the local one.</param>
    internal sealed record TimeInput([property: JsonPropertyName("time_zone")] string? TimeZone = null);

    /// <summary>
    /// The arguments of the tool that finds tools.
    /// </summary>
    /// <param name="Query">The words to look for, or <see langword="null" /> to list the names.</param>
    /// <param name="MaxResults">The most matches to return, or <see langword="null" /> for the default.</param>
    internal sealed record ToolSearchInput(string? Query = null, [property: JsonPropertyName("max_results")] int? MaxResults = null);
}
