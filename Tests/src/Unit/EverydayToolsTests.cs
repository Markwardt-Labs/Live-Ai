namespace Markwardt.LiveAi.Tests.Unit;

public sealed class EverydayToolsTests
{
    private readonly ManualTime time = new();

    private async Task<string> Run(PromptTool tool, string json)
        => await tool.Run(JsonDocument.Parse(json).RootElement, CancellationToken.None);

    private PromptTool Tool(string name, string description)
        => new() { Name = name, Description = description, InputSchema = JsonDocument.Parse("""{"type":"object","properties":{"x":{"type":"string"}}}""").RootElement, Handler = (_, _) => Task.FromResult<PromptToolResult>("ok") };

    [Fact]
    public async Task CurrentTime_TellsUtcAndTheLocalZoneOfTheClockItIsGiven()
    {
        PromptTool tool = new EverydayTools(time).CreateTime();

        string text = await Run(tool, "{}");

        Assert.Equal("current_time", tool.Name);
        Assert.Contains("UTC: Thursday 2026-01-01 00:00:00", text, StringComparison.Ordinal);
        Assert.Contains("Local: ", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CurrentTime_InAZoneTheAiNames_TellsTheTimeThere()
    {
        PromptTool tool = new EverydayTools(time).CreateTime();

        Assert.Contains("Thursday 2026-01-01 09:00:00 +09:00 (Asia/Tokyo)", await Run(tool, """{"time_zone":"Asia/Tokyo"}"""), StringComparison.Ordinal);
        Assert.StartsWith("Thursday 2026-01-01 00:00:00 +00:00 (UTC)", await Run(tool, """{"time_zone":"UTC"}"""), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CurrentTime_RefusesAZoneItDoesNotKnow()
    {
        PromptTool tool = new EverydayTools(time).CreateTime();

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(tool, """{"time_zone":"Mars/Olympus"}"""));

        Assert.Contains("Mars/Olympus", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolSearch_RanksByTheNameBeforeTheDescriptionAndGivesTheInputSchema()
    {
        PromptTool[] tools = [Tool("read_file", "Reads a text file"), Tool("send_email", "Sends a message to someone; a file can be attached"), Tool("weather", "Looks up the forecast")];
        PromptTool search = new EverydayTools().CreateToolSearch(() => tools);

        string text = await Run(search, """{"query":"file"}""");

        Assert.Equal("tool_search", search.Name);
        Assert.StartsWith("read_file: Reads a text file\ninput schema: {", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("send_email", StringComparison.Ordinal) > text.IndexOf("read_file", StringComparison.Ordinal));
        Assert.DoesNotContain("weather", text, StringComparison.Ordinal);
        Assert.Contains("\"properties\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolSearch_FindsAToolByItsExactNameAndLimitsTheCount()
    {
        PromptTool[] tools = [.. Enumerable.Range(1, 8).Select(number => Tool($"tool_{number}", "common words")), Tool("exact", "unrelated")];
        PromptTool search = new EverydayTools().CreateToolSearch(() => tools);

        string exact = await Run(search, """{"query":"exact"}""");
        string limited = await Run(search, """{"query":"common","max_results":3}""");

        Assert.StartsWith("exact: unrelated", exact, StringComparison.Ordinal);
        Assert.Equal(3, limited.Split("input schema:").Length - 1);
    }

    [Fact]
    public async Task ToolSearch_WithoutWordsListsTheNamesAndWithWordsThatMatchNothingSaysSo()
    {
        PromptTool[] tools = [Tool("a_tool", "x"), Tool("b_tool", "y")];
        PromptTool search = new EverydayTools().CreateToolSearch(() => tools);

        Assert.Equal("2 tools:\n- a_tool\n- b_tool", await Run(search, "{}"));
        Assert.StartsWith("No tool matches 'zzz'", await Run(search, """{"query":"zzz"}"""), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolSearch_SeesTheToolsAsTheyAreWhenItIsCalled()
    {
        List<PromptTool> tools = [Tool("first", "a")];
        PromptTool search = new EverydayTools().CreateToolSearch(() => tools);

        tools.Add(Tool("second", "b"));

        Assert.Contains("second", await Run(search, "{}"), StringComparison.Ordinal);
    }
}
