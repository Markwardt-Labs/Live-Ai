namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptToolSetTests
{
    private readonly Mock<IPromptToolHost> host = new();

    private readonly Mock<IPromptLibraryTools> library = new();

    private readonly Mock<IPromptEngine> engine = new();

    private readonly List<Mock<IPromptToolServer>> servers = [];

    private readonly List<PromptHelper?> delegated = [];

    private readonly PromptSessionSettings settings;

    private readonly PromptToolSet tools;

    private PromptFileView view = new("/work", new MemoryStore());

    private readonly PromptToolCalls calls = new(TimeProvider.System, _ => { });

    private Func<string, bool, string?, CancellationToken, Task<string>>? delegating;

    public PromptToolSetTests()
    {
        settings = new PromptSessionSettings(new PromptSessionRecordBuilder().Build(engine.Object), []);
        library.OfferTheEverydayTools();
        library.Setup(mock => mock.Create(It.IsAny<IStore>())).Returns(() => [Tool("read_file")]);
        library.Setup(mock => mock.CreateShell(It.IsAny<string>(), It.IsAny<IPromptTasks>())).Returns(() => Tool("shell"));
        library.Setup(mock => mock.CreateTasks(It.IsAny<IPromptTasks>())).Returns(() => [Tool("task_wait")]);
        library.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>()))
            .Returns((Func<string, bool, string?, CancellationToken, Task<string>> run, IPromptTasks _, IReadOnlyList<PromptHelper> _, bool _) =>
            {
                delegating = run;
                return Tool("delegate");
            });
        host.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(() =>
        {
            Mock<IPromptToolServer> server = new();
            server.SetupGet(mock => mock.Endpoint).Returns(new ToolEndpoint { Url = $"http://127.0.0.1:{servers.Count}/mcp", Token = "t", Names = [] });
            servers.Add(server);
            return server.Object;
        });
        PromptToolHandlers handlers = new()
        {
            Respond = Tool("respond"),
            Ask = (_, _) => throw new InvalidOperationException(),
            Delegate = (_, _, helper, _) =>
            {
                delegated.Add(helper);
                return Task.FromResult("done");
            },
            Helpers = () => settings.Helpers,
            FileLimit = () => 1
        };
        tools = new PromptToolSet(host.Object, library.Object, Mock.Of<IPromptTasks>(), handlers, calls, _ => { }, _ => new FakeImageGenerator(), () => null);
    }

    private PromptTool Tool(string name, string description = "d")
        => new() { Name = name, Description = description, InputSchema = JsonDocument.Parse("""{"type":"object"}""").RootElement, Handler = (_, _) => Task.FromResult<PromptToolResult>("ok") };

    private Task<ToolEndpoint> Serve(CancellationToken cancellation = default)
        => tools.Serve(new PromptToolOffer { Settings = settings.Snapshot(), View = view, Engine = engine.Object }, cancellation);

    private PromptHelper Helper(string name)
        => new() { Name = name, Description = "d", Setup = new ClaudeSetup() };

    [Fact]
    public async Task AHelperThatWasTakenAway_IsRefusedWhileThePromptThatShowedItRuns()
    {
        settings.Delegation = PromptDelegation.Open;
        settings.Helpers = [Helper("deep")];
        await Serve();
        settings.Helpers = [];

        await Assert.ThrowsAsync<InvalidOperationException>(() => delegating!("task", false, "deep", CancellationToken.None));

        Assert.Empty(delegated);
    }

    [Fact]
    public async Task Serve_Again_KeepsTheServerAndEveryTool()
    {
        ToolEndpoint first = await Serve();
        IReadOnlyList<PromptTool> offered = tools.Offered;

        Assert.Equal(first, await Serve());

        Assert.Equal(offered.Select(tool => tool.Handler), tools.Offered.Select(tool => tool.Handler));
        Assert.Single(servers).Verify(mock => mock.Replace(It.IsAny<IReadOnlyList<PromptTool>>()), Times.Never);
    }

    [Fact]
    public async Task Serve_WithOtherFiles_MakesTheFileToolsAgainBehindTheSameServer()
    {
        await Serve();
        view = new PromptFileView("/work", new MemoryStore());

        await Serve();

        library.Verify(mock => mock.Create(view.Files), Times.Once);
        library.Verify(mock => mock.CreateTime(), Times.Once);
        Assert.Single(servers).Verify(mock => mock.Replace(It.IsAny<IReadOnlyList<PromptTool>>()), Times.Once);
    }

    [Fact]
    public async Task Serve_WithAnotherOffer_StopsTheServerBeforeTheNextStarts()
    {
        await Serve();
        servers[0].Setup(mock => mock.DisposeAsync()).Callback(() => Assert.Single(servers));
        settings.IsShellAllowed = true;

        ToolEndpoint endpoint = await Serve();

        Assert.Equal(2, servers.Count);
        servers[0].Verify(mock => mock.DisposeAsync(), Times.Once);
        Assert.True(endpoint.HasShell);
        Assert.Contains(tools.Offered, tool => tool.Name == "shell");
    }

    [Fact]
    public async Task Serve_WithTwoToolsOfOneName_FailsAndKeepsWhatWasOffered()
    {
        await Serve();
        IReadOnlyList<PromptTool> offered = tools.Offered;
        settings.Tools.Add(Tool("Read_File"));

        await Assert.ThrowsAsync<PromptException>(() => Serve());

        Assert.Same(offered, tools.Offered);
        servers[0].Verify(mock => mock.DisposeAsync(), Times.Never);
    }

    [Fact]
    public async Task Serve_Cancelled_StartsNothing()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Serve(new CancellationToken(true)));

        Assert.Empty(servers);
    }

    [Fact]
    public async Task Delegating_GivesTheHelperThatWasChosenAmongThoseOfTheSession()
    {
        settings.Helpers = [Helper("quick"), Helper("deep")];
        await Serve();
        // A change, and a new one, count from the next prompt.
        settings.Helpers = [Helper("quick"), Helper("deep") with { Description = "changed" }, Helper("other")];

        await delegating!("task", false, "DEEP", CancellationToken.None);
        await delegating("task", false, null, CancellationToken.None);

        Assert.Equal(["deep", null], delegated.Select(helper => helper?.Name));
        Assert.Equal("d", delegated[0]!.Description);
        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => delegating("task", false, "other", CancellationToken.None));
        Assert.Contains("quick, deep", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InterruptAndFinish_ReachTheServerWhenThereIsOne()
    {
        tools.Interrupt();
        await tools.Finish();
        await Serve();

        tools.Interrupt();
        await tools.Finish();
        await tools.DisposeAsync();
        tools.Interrupt();

        servers[0].Verify(mock => mock.Interrupt(), Times.Once);
        servers[0].Verify(mock => mock.Finish(), Times.Once);
        Assert.Empty(tools.Offered);
    }
}
