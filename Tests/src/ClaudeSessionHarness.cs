namespace Markwardt.LiveAi.Tests;

/// <summary>
/// The real prompter over the stand-in for Claude Code, which also runs the local sessions, and the one for Codex as the other provider.
/// </summary>
internal sealed class ClaudeSessionHarness : SessionHarness
{
    private readonly ClaudeStandIn tool = new();

    private readonly CodexStandIn other = new();

    private readonly RecordingToolHost tools = new();

    private readonly ListLogger log = new();

    public ClaudeSessionHarness(TimeProvider? time = null)
        => Prompter = TestServices.MakePrompter(setup => setup is CodexSetup ? other.Engine : tool.Engine, Temp.Combine("data"), tools, time, log);

    public override IPrompter Prompter { get; }

    public override bool IsBusy => tool.IsBusy;

    public override IReadOnlyList<string> Kept => [Temp.Combine("data"), tool.Temp.Combine("claude-state")];

    public override void Release()
        => tool.Release();

    public override void Reset()
        => tool.Reset();

    public override string Told()
        => File.Exists(tool.Temp.Combine("inputs.txt")) ? tool.Given() : string.Empty;

    // The stand-in cannot call tools, so the tool is called for it.
    public override async Task Answer(string marker, string answer)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        System.Text.RegularExpressions.Match request;

        while (!(request = Regex.Match(Told(), $"Request (r[0-9a-f]+): {marker}")).Success)
        {
            await Task.Delay(20, limit.Token);
        }

        JsonNode given = answer.StartsWith('{') ? JsonNode.Parse(answer)! : JsonValue.Create(answer);
        await Call("respond", new JsonObject { ["request_id"] = request.Groups[1].Value, ["answer"] = given });
        Release();
    }

    public override Task EndTask(IPromptSession session)
        => Call("shell", new JsonObject { ["command"] = "echo mk-done-task", ["background"] = true });

    public override int Works()
        => log.Entries.Count(entry => entry.Message.Contains("Working", StringComparison.Ordinal));

    public override async Task Released()
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        Assert.NotEmpty(tool.Pids());

        while (tool.Pids().Any(tool.Alive))
        {
            await Task.Delay(20, limit.Token);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await tool.DisposeAsync();
        await other.DisposeAsync();
        await base.DisposeAsync();
    }

    private async Task Call(string name, JsonObject arguments)
    {
        using JsonDocument input = JsonDocument.Parse(arguments.ToJsonString());
        await tools.Started[^1].Single(tool => tool.Name == name).Run(input.RootElement, CancellationToken.None);
    }
}
