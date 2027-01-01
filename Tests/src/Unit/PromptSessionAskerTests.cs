namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSessionAskerTests
{
    private readonly Mock<IPromptSessionStore> store = new();

    private readonly Mock<IPromptEngine> engine = new();

    private readonly Mock<IPromptToolService> provider = new();

    private readonly Mock<ITurnRunner> runner = new();

    private readonly Mock<IPromptToolHost> toolHost = new();

    private readonly Mock<IPromptSessionOpener> opener = new();

    private readonly List<IReadOnlyList<PromptTool>> served = [];

    public PromptSessionAskerTests()
    {
        store.Setup(mock => mock.GetWorkspaceFolder(It.IsAny<Guid>())).Returns((Guid id) => TestWorkspaces.Of(id));
        store.SetupGet(mock => mock.Locks).Returns(new PromptSessionLocks(null));
        store.Setup(mock => mock.List(It.IsAny<CancellationToken>())).ReturnsAsync(new PromptStoredSessions([], true));
        engine.SetupGet(mock => mock.Identifier).Returns("Fake");
        engine.Setup(mock => mock.Plain(It.IsAny<PromptInput>())).Returns((PromptInput turn) => turn.Text);
        engine.Setup(mock => mock.CreateStart(It.IsAny<PromptEngineStart>())).Returns(new ProcessStartInfo("tool"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Callback<IReadOnlyList<PromptTool>, IPromptToolCalls?>((tools, _) => served.Add(tools)).Returns(() => Server().Object);
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events());
        provider.Setup(mock => mock.Select(It.IsAny<PromptModelRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptModelSelection { Model = TestModels.Model, Settings = new Dictionary<string, string>() });
    }

    private PromptSession Session()
        => new(new PromptSessionRecordBuilder().Build(engine.Object), null, store.Object, provider.Object, engine.Object, runner.Object, toolHost.Object, new PromptLibraryTools(), opener.Object);

    private Mock<IPromptToolServer> Server()
    {
        Mock<IPromptToolServer> server = new();
        server.SetupGet(mock => mock.Endpoint).Returns(new ToolEndpoint { Url = "http://127.0.0.1:1/mcp", Token = "t", Names = [] });
        return server;
    }

    private async IAsyncEnumerable<PromptEngineEvent> Events()
    {
        await Task.Yield();
        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = "done" };
        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Finished, Text = string.Empty };
    }

    private Task<string> Call(PromptTool tool, string arguments)
        => tool.Run(JsonDocument.Parse(arguments).RootElement, CancellationToken.None);

    [Fact]
    public async Task WithoutAnAsker_TheAiIsOfferedNoQuestionTool()
    {
        await Session().Request("go");

        Assert.DoesNotContain(served.Single(), tool => tool.Name == "ask_user");
    }

    [Fact]
    public async Task WithAnAsker_TheAiIsOfferedTheQuestionToolAndItsQuestionsReachTheAsker()
    {
        PromptSession session = Session();
        PromptQuestion? asked = null;
        session.Transient.Asker = (question, _) =>
        {
            asked = question;
            return Task.FromResult(PromptAnswer.Write("blue"));
        };

        await session.Request("go");

        PromptTool ask = Assert.Single(served.Single(), tool => tool.Name == "ask_user");
        Assert.Equal("blue", await Call(ask, """{"question":"Which colour?"}"""));
        Assert.Equal("Which colour?", asked!.Text);
        Assert.Equal((null, 0, false, true), (asked.Header, asked.Options.Count, asked.AllowsMultiple, asked.AllowsOther));
        Assert.Contains("question", ask.InputSchema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public async Task AQuestionWithOptions_ReachesTheAskerWithThemAndTheChosenLabelsReachTheAi()
    {
        List<PromptQuestion> asked = [];
        PromptTool ask = await Ask((question, _) =>
        {
            asked.Add(question);
            return Task.FromResult(question.AllowsMultiple ? PromptAnswer.Choose("Red", "Blue") : PromptAnswer.Choose("Red"));
        });

        string one = await Call(ask, """{"question":"Which?","header":"Colour","options":[{"label":"Red","description":"warm"},{"label":"Blue"}],"allows_other":false}""");
        string several = await Call(ask, """{"question":"Which?","options":[{"label":"Red"},{"label":"Blue"}],"allows_multiple":true}""");

        Assert.Equal("""{"chosen":["Red"]}""", one);
        Assert.Equal("""{"chosen":["Red","Blue"]}""", several);
        Assert.Equal(("Colour", false, false), (asked[0].Header, asked[0].AllowsMultiple, asked[0].AllowsOther));
        Assert.Equal([new PromptQuestionOption { Label = "Red", Description = "warm" }, new PromptQuestionOption { Label = "Blue" }], asked[0].Options);
        Assert.Equal((true, true), (asked[1].AllowsMultiple, asked[1].AllowsOther));
    }

    [Theory]
    [InlineData(false, false, new[] { "Green" }, null, null)]
    [InlineData(false, false, new string[0], null, null)]
    [InlineData(false, false, new[] { "Red", "Blue" }, null, null)]
    [InlineData(false, true, new[] { "Red" }, "and green", null)]
    [InlineData(false, false, new string[0], "green", null)]
    [InlineData(true, false, new[] { "Red", "Red" }, null, null)]
    [InlineData(false, true, new string[0], "green", """{"chosen":[],"other":"green"}""")]
    [InlineData(true, false, new string[0], null, """{"chosen":[]}""")]
    [InlineData(true, true, new[] { "Red" }, "green", """{"chosen":["Red"],"other":"green"}""")]
    public async Task AnAnswerIsCheckedAgainstTheOptions(bool multiple, bool otherAllowed, string[] choices, string? other, string? expected)
    {
        PromptTool ask = await Ask((_, _) => Task.FromResult(new PromptAnswer { Choices = choices, Other = other }));
        Task<string> answering = Call(ask, $$"""{"question":"Which?","options":[{"label":"Red"},{"label":"Blue"}],"allows_multiple":{{(multiple ? "true" : "false")}},"allows_other":{{(otherAllowed ? "true" : "false")}}}""");

        if (expected is null)
        {
            Assert.Contains("does not fit", (await Assert.ThrowsAsync<InvalidOperationException>(() => answering)).Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(expected, await answering);
        }
    }

    [Theory]
    [InlineData("""{"question":"Which?","options":[{"label":"Red"},{"label":"Red"}]}""")]
    [InlineData("""{"question":"Which?","options":[{"label":" "}]}""")]
    public async Task OptionsWithoutLabelsOfTheirOwn_AreRefused(string arguments)
    {
        PromptTool ask = await Ask((_, _) => Task.FromResult(new PromptAnswer()));

        await Assert.ThrowsAsync<ArgumentException>(() => Call(ask, arguments));
    }

    private async Task<PromptTool> Ask(PromptAsker asker)
    {
        PromptSession session = Session();
        session.Transient.Asker = asker;
        await session.Request("go");
        return served.Single().Single(tool => tool.Name == "ask_user");
    }

    [Fact]
    public async Task TheAskerIsReadWhenTheQuestionArrives_SoClearingItLeavesAnErrorForTheAi()
    {
        PromptSession session = Session();
        session.Transient.Asker = (_, _) => Task.FromResult(PromptAnswer.Write("yes"));
        await session.Request("go");
        PromptTool ask = served.Single().Single(tool => tool.Name == "ask_user");

        session.Transient.Asker = null;

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => Call(ask, """{"question":"Sure?"}"""));
        Assert.Contains("No one is available", error.Message);
    }

    [Fact]
    public async Task AnAskerThatThrows_FailsTheCallAndANullReplyBecomesEmptyText()
    {
        PromptSession session = Session();
        session.Transient.Asker = (question, _) => question.Text == "boom" ? throw new IOException("window closed") : Task.FromResult<PromptAnswer>(null!);
        await session.Request("go");
        PromptTool ask = served.Single().Single(tool => tool.Name == "ask_user");

        await Assert.ThrowsAsync<IOException>(() => Call(ask, """{"question":"boom"}"""));
        Assert.Equal(string.Empty, await Call(ask, """{"question":"quiet"}"""));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => Call(ask, """{"question":"  "}"""));
    }

    [Fact]
    public async Task SettingOrClearingTheAsker_ChangesWhatIsServedAndSettingItAgainDoesNotRestartTheServer()
    {
        PromptSession session = Session();
        PromptAsker asker = (_, _) => Task.FromResult(PromptAnswer.Write("a"));

        await session.Request("one");
        session.Transient.Asker = asker;
        await session.Request("two");
        session.Transient.Asker = (_, _) => Task.FromResult(PromptAnswer.Write("b"));
        await session.Request("three");
        session.Transient.Asker = null;
        await session.Request("four");

        Assert.Equal([false, true, false], served.Select(tools => tools.Any(tool => tool.Name == "ask_user")));
    }

    [Fact]
    public void TheNamesOfTheLibrarysOwnToolsAreTakenWhateverTheirCase()
    {
        PromptSession session = Session();

        foreach (string name in new[] { "ask_user", "ASK_USER", "respond", "Respond", "shell", "Read_File" })
        {
            Assert.Throws<ArgumentException>(() => session.Transient.Tools.Add(new PromptTool { Name = name, Description = "x", InputSchema = JsonDocument.Parse("""{"type":"object"}""").RootElement, Handler = (_, _) => Task.FromResult<PromptToolResult>("ok") }));
        }
    }
}
