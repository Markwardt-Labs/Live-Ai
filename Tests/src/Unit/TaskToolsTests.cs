namespace Markwardt.LiveAi.Tests.Unit;

public sealed class TaskToolsTests
{
    private async Task<string> Run(PromptTool tool, string json)
        => await tool.Run(JsonDocument.Parse(json).RootElement, CancellationToken.None);

    [Fact]
    public async Task Delegate_GivesTheTaskAndTheChoiceOfSharingTheConversationToTheSessionAndReturnsItsAnswer()
    {
        List<(string Task, bool Share)> asked = [];
        PromptTool tool = new TaskTools().CreateDelegate((task, share, _, _) =>
        {
            asked.Add((task, share));
            return Task.FromResult("found it");
        }, new PromptTasks(), [], false);

        string plain = await Run(tool, """{"task":"  look into x  "}""");
        string shared = await Run(tool, """{"task":"look into y","share_context":true}""");

        Assert.Equal(("delegate", "found it", "found it"), (tool.Name, plain, shared));
        Assert.Equal([("look into x", false), ("look into y", true)], asked);
    }

    [Fact]
    public async Task Delegate_WithChoices_ShowsTheAiTheirNamesAndDescriptionsAndNothingOfTheirSetups()
    {
        PromptHelper[] helpers = [new() { Name = "searcher", Description = "Finds things", Setup = new CodexSetup { ApiKey = "secret-key" } }];
        string? chosen = null;
        PromptTool tool = new TaskTools().CreateDelegate((_, _, helper, _) => Task.FromResult(chosen = helper ?? "none"), new PromptTasks(), helpers, false);

        await Run(tool, """{"task":"look","helper":" searcher "}""");

        Assert.Equal("searcher", chosen);
        Assert.Contains("- searcher: Finds things", tool.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-key", tool.Description + tool.InputSchema.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("""["searcher"]""", tool.InputSchema.GetProperty("properties").GetProperty("helper").GetProperty("enum").GetRawText());
        Assert.DoesNotContain("helper", tool.InputSchema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public void Delegate_WhenAChoiceIsRequired_RequiresTheHelperInTheSchema()
    {
        PromptHelper[] helpers = [new() { Name = "searcher", Description = "Finds things", Setup = new CodexSetup() }];

        PromptTool tool = new TaskTools().CreateDelegate((_, _, _, _) => Task.FromResult("never"), new PromptTasks(), helpers, true);

        Assert.Contains("helper", tool.InputSchema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public void Delegate_WithoutChoices_HasNoHelperToName()
    {
        PromptTool tool = new TaskTools().CreateDelegate((_, _, _, _) => Task.FromResult("never"), new PromptTasks(), [], false);

        Assert.False(tool.InputSchema.GetProperty("properties").TryGetProperty("helper", out _));
    }

    [Fact]
    public async Task Delegate_RefusesAnEmptyTask()
    {
        PromptTool tool = new TaskTools().CreateDelegate((_, _, _, _) => Task.FromResult("never"), new PromptTasks(), [], false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(tool, """{"task":" "}"""));
    }
}
