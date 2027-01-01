namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSessionStructuredTests
{
    private readonly Mock<IPromptSessionStore> store = new();

    private readonly Mock<IPromptToolService> provider = new();

    private readonly Mock<IPromptEngine> engine = new();

    private readonly Mock<ITurnRunner> runner = new();

    private readonly Mock<IPromptToolHost> toolHost = new();

    private readonly Mock<IPromptLibraryTools> libraryTools = new();

    private readonly Mock<IPromptSessionOpener> opener = new();

    private readonly Queue<string?> replies = new();

    private readonly List<string> prompts = [];

    private readonly PromptRequestOptions options = new() { Schema = JsonDocument.Parse("""{"type":"object","properties":{"word":{"type":"string"}},"required":["word"]}""").RootElement };

    public PromptSessionStructuredTests()
    {
        store.Setup(mock => mock.GetWorkspaceFolder(It.IsAny<Guid>())).Returns((Guid id) => TestWorkspaces.Of(id));
        store.SetupGet(mock => mock.Locks).Returns(new PromptSessionLocks(null));
        store.Setup(mock => mock.List(It.IsAny<CancellationToken>())).ReturnsAsync(new PromptStoredSessions([], true));
        engine.SetupGet(mock => mock.Identifier).Returns("Fake");
        engine.Setup(mock => mock.Plain(It.IsAny<PromptInput>())).Returns((PromptInput turn) => turn.Text);
        engine.Setup(mock => mock.FormatSchema(It.IsAny<JsonElement>())).Returns((JsonElement schema) => schema.GetRawText());
        engine.Setup(mock => mock.CreateStart(It.IsAny<PromptEngineStart>())).Returns(new ProcessStartInfo("tool"));
        libraryTools.SetupGet(mock => mock.Names).Returns([]);
        libraryTools.OfferTheEverydayTools();
        libraryTools.Setup(mock => mock.Create(It.IsAny<IStore>())).Returns([]);
        Mock<IPromptToolServer> server = new();
        server.SetupGet(mock => mock.Endpoint).Returns(new ToolEndpoint { Url = "http://127.0.0.1:1/mcp", Token = "t", Names = [] });
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(server.Object);
        provider.Setup(mock => mock.Select(It.IsAny<PromptModelRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptModelSelection { Model = new PromptModel { Id = "model" }, Settings = new Dictionary<string, string>() });
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns((IPromptEngine _, ProcessStartInfo _, string prompt, CancellationToken _) => Turn(prompt));
    }

    private PromptSession Session()
        => new(new PromptSessionRecordBuilder().Build(engine.Object), null, store.Object, provider.Object, engine.Object, runner.Object, toolHost.Object, libraryTools.Object, opener.Object);

    private async IAsyncEnumerable<PromptEngineEvent> Turn(string prompt)
    {
        await Task.Yield();
        prompts.Add(prompt);

        if (replies.Dequeue() is { } reply)
        {
            yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = reply };
        }

        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Event, Event = new PromptUsageEvent { Usage = new PromptUsage { InputTokens = 1 } } };
        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Finished };
    }

    [Fact]
    public async Task Request_AWrongAnswer_IsSentBackWithWhatIsWrong()
    {
        replies.Enqueue("""{"word":1}""");
        replies.Enqueue("""{"word":"right"}""");
        await using PromptSession session = Session();

        IPromptWork work = session.Start("go", options);
        PromptResult result = await work.Result;

        Assert.Equal("""{"word":"right"}""", result.Text);
        Assert.Equal(["""{"word":1}""", """{"word":"right"}"""], (await work.Events().ToListAsync()).OfType<PromptMessageEvent>().Select(message => message.Text));
        Assert.Equal(2, prompts.Count);
        Assert.Contains("$.word: has to be of type string.", prompts[1]);
        Assert.Equal(2, session.Usage.InputTokens);
    }

    [Fact]
    public async Task Request_AnAnswerThatStaysWrong_IsAskedForTwiceMoreAndThenFails()
    {
        replies.Enqueue("no");
        replies.Enqueue("no");
        replies.Enqueue("{}");
        await using PromptSession session = Session();

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => session.Request("go", options));

        Assert.Equal("{}", exception.Output);
        Assert.Equal(3, prompts.Count);
        Assert.Equal(3, session.Usage.InputTokens);
    }

    [Fact]
    public async Task Request_NoAnswer_IsAskedForAgain()
    {
        replies.Enqueue(null);
        replies.Enqueue("""{"word":"late"}""");
        await using PromptSession session = Session();

        Assert.Equal("""{"word":"late"}""", await session.Request("go", options));
    }

    [Fact]
    public async Task Request_ASchemaTheToolRefuses_IsAskedForInThePromptAndTheAnswerIsBared()
    {
        engine.Setup(mock => mock.FormatSchema(It.IsAny<JsonElement>())).Returns((string?)null);
        replies.Enqueue("```json\n{\"word\":\"fenced\"}\n```");
        await using PromptSession session = Session();

        Assert.Equal("""{"word":"fenced"}""", await session.Request("go", options));
        Assert.Contains("follows this JSON Schema", prompts.Single());
        Assert.Contains(options.Schema!.Value.GetRawText(), prompts.Single());
    }

    [Theory]
    [InlineData("""{"type":"result","subtype":"error_max_structured_output_retries","is_error":true,"session_id":"s"}""")]
    [InlineData("""{"type":"result","terminal_reason":"structured_output_retry_exhausted","is_error":true,"session_id":"s"}""")]
    public void Claude_GivingUpOnTheSchema_EndsTheTurnWithoutAFailure(string line)
    {
        IReadOnlyList<PromptEngineEvent> events = ((IPromptEngine)new ClaudeEngine()).Parse(line);

        Assert.DoesNotContain(events, output => output.Kind == PromptEngineEventKind.Failed);
        Assert.Equal(PromptEngineEventKind.Finished, events[^1].Kind);
    }
}
