namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ReadOnlySessionTests : IAsyncLifetime
{
    private readonly ClaudeStandIn tool = new();

    private readonly RecordingToolHost tools = new();

    private readonly string workspace;

    private readonly Prompter prompter;

    public ReadOnlySessionTests()
    {
        workspace = Directory.CreateDirectory(tool.Temp.Combine("project")).FullName;
        prompter = TestServices.MakePrompter(_ => tool.Engine, tool.Temp.Combine("data"), tools);
    }

    public Task InitializeAsync()
        => Task.CompletedTask;

    public async Task DisposeAsync()
        => await tool.DisposeAsync();

    private Task<IPromptSession> Create(PromptSessionOptions options)
        => prompter.Create(new ClaudeSetup { WorkspacePath = workspace, ApiKey = "key" }, options);

    [Fact]
    public async Task WhatRanWhileTheWorkspaceCouldBeChanged_IsStoppedBeforeTheFirstPromptThatOnlyReads()
    {
        await using IPromptSession session = await Create(new PromptSessionOptions { IsShellAllowed = true });
        await session.Request("mk-say-alpha");
        await tools.Started[^1].Call("shell", new { command = "sleep 3; echo changed > late.txt", background = true });
        IReadOnlyList<PromptTool> before = tools.Started[^1];

        session.Apply(new PromptSessionOptions { IsShellAllowed = false, IsWorkspaceWriteAllowed = false });
        await session.Request("mk-say-beta");

        Assert.Contains("these background tasks were stopped: task-1", tool.Given(), StringComparison.Ordinal);
        Assert.NotSame(before, tools.Started[^1]);
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.Empty(Directory.EnumerateFileSystemEntries(workspace));
    }

    [Fact]
    public async Task ARequestOnABranchAndASessionThatIsLoaded_OnlyReadToo()
    {
        IPromptSession session = await Create(new PromptSessionOptions { IsWorkspaceWriteAllowed = false });
        await session.Request("mk-say-alpha");
        int served = tools.Started.Count;

        await session.Request("mk-say-beta", new PromptRequestOptions { Mode = PromptRequestMode.Fork });

        Assert.True(tools.Started.Count > served);
        await Refused();
        await session.DisposeAsync();
        await using IPromptSession loaded = await prompter.Load(session.Id);
        await loaded.Request("mk-say-gamma");
        await Refused();
        Assert.Empty(Directory.EnumerateFileSystemEntries(workspace));
    }

    private Task Refused()
        => Assert.ThrowsAsync<UnauthorizedAccessException>(() => tools.Started[^1].Call("write_file", new { path = "new.txt", content = "changed" }));
}
