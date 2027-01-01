namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSessionTests
{
    private readonly Mock<IPromptSessionStore> store = new();

    private readonly Mock<IPromptEngine> engine = new();

    private readonly Mock<IPromptToolService> provider = new();

    private readonly Mock<ITurnRunner> runner = new();

    private readonly Mock<IPromptProcess> process = new();

    private readonly Mock<IPromptToolHost> toolHost = new();

    private readonly Mock<IPromptLibraryTools> libraryTools = new();

    private readonly Mock<IPromptSessionOpener> opener = new();

    private PromptSessionRecord Record(string? aiSessionId = null)
        => new PromptSessionRecordBuilder { AiSessionId = aiSessionId }.Build(engine.Object);

    public PromptSessionTests()
    {
        store.Setup(mock => mock.GetWorkspaceFolder(It.IsAny<Guid>())).Returns((Guid id) => TestWorkspaces.Of(id));
        store.SetupGet(mock => mock.Locks).Returns(new PromptSessionLocks(null));
        store.Setup(mock => mock.List(It.IsAny<CancellationToken>())).ReturnsAsync(new PromptStoredSessions([], true));
        engine.SetupGet(mock => mock.Identifier).Returns("Fake");
        libraryTools.SetupGet(mock => mock.Names).Returns(["read_file"]);
        engine.Setup(mock => mock.Plain(It.IsAny<PromptInput>())).Returns((PromptInput turn) => turn.Text);
        libraryTools.SetupGet(mock => mock.ShellName).Returns("shell");
        libraryTools.OfferTheEverydayTools();
        libraryTools.Setup(mock => mock.CreateShell(It.IsAny<string>(), It.IsAny<IPromptTasks>())).Returns(() => Tool("shell"));
        libraryTools.Setup(mock => mock.Create(It.IsAny<IStore>())).Returns([]);
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(() => Server().Object);
        provider.Setup(mock => mock.Select(It.IsAny<PromptModelRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PromptModelRequest request, string? _, CancellationToken _) => new PromptModelSelection
            {
                Model = new PromptModel { Id = request.Model.Capability switch { PromptCapability.Fast => "haiku", PromptCapability.Balanced => "sonnet", PromptCapability.Strong => "opus", _ => "fable" }, Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "medium", "high", "max"])] },
                Settings = new Dictionary<string, string> { ["effort"] = request.Effort.Effort.ToString()!.ToLowerInvariant() }
            });
    }

    private PromptSession Session(PromptSessionRecord record, string? apiKey = null, Func<PromptImageSetup, IPromptImageGenerator>? generators = null, PromptImageSetup? images = null, IToolProcessStarter? starter = null, IPromptSessionLock? hold = null, TimeProvider? time = null)
    {
        engine.Setup(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == apiKey))).Returns(new ProcessStartInfo("tool"));
        return new PromptSession(record, apiKey, store.Object, provider.Object, engine.Object, runner.Object, toolHost.Object, libraryTools.Object, opener.Object, generators: generators, time: time, environment: new PromptEnvironment { ImageGeneration = images, ToolProcesses = starter }, hold: hold);
    }

    private async IAsyncEnumerable<PromptEngineEvent> Failing()
    {
        await Task.Yield();
        bool fails = true;

        if (fails)
        {
            throw new PromptException("Fake stopped.");
        }

        yield break;
    }

    private async IAsyncEnumerable<PromptEngineEvent> Events(params PromptEngineEvent[] events)
    {
        foreach (PromptEngineEvent output in events)
        {
            await Task.Yield();
            yield return output;
        }
    }

    private PromptEngineEvent Event(PromptEngineEventKind kind, string text = "")
        => new() { Kind = kind, Text = text };

    [Fact]
    public async Task Send_ReportsEachReplyAndStoresTheNewProviderSession()
    {
        PromptSession session = Session(Record());
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "hi", It.IsAny<CancellationToken>()))
            .Returns(Events(Event(PromptEngineEventKind.Session, "abc"), Event(PromptEngineEventKind.Reply, "one"), Event(PromptEngineEventKind.Reply, "two"), Event(PromptEngineEventKind.Finished)));

        List<string> replies = await session.Messages("hi");

        Assert.Equal(["one", "two"], replies);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(saved => saved.Id.ToString("N") == session.Id && saved.AiSessionId == "abc" && saved.Unfinished != null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Send_StoresOnlyWhatItWorksOnForAProviderSessionThatIsAlreadyKnown()
    {
        PromptSession session = Session(Record("abc"));
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), "hi", It.IsAny<CancellationToken>()))
            .Returns(Events(Event(PromptEngineEventKind.Session, "abc"), Event(PromptEngineEventKind.Finished)));

        await session.Messages("hi");

        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => link.Unfinished != null && link.Unfinished.Input == "hi"), It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => link.Unfinished == null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Send_StartsTheProcessFromTheCurrentRecord()
    {
        PromptSession session = Session(Record());
        runner.SetupSequence(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Events(Event(PromptEngineEventKind.Session, "abc")))
            .Returns(Events());

        await session.Messages("one");
        await session.Messages("two");

        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.AiSessionId == null && start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Once);
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.AiSessionId == "abc" && start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Once);
    }

    [Fact]
    public void Model_StartsWithThatOfTheRecord()
    {
        PromptSession session = Session(Record());

        Assert.Equal(("sonnet", "high"), (session.Model?.ModelName, session.Model?.Effort));
    }

    [Fact]
    public async Task Model_ChangesWhenAPromptChoosesAnotherAndAnEventSaysSo()
    {
        PromptSession session = Session(Record());
        Plain();
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await session.Request("one");
        session.Configuration.Model = PromptCapability.Strong;
        session.Configuration.Effort = PromptEffort.Low;
        await session.Request("two");
        await session.Request("three");

        Assert.Equal(("opus", "low"), (session.Model?.ModelName, session.Model?.Effort));
        PromptModelEvent changed = Assert.Single(recorder.Values.OfType<PromptModelEvent>());
        Assert.Equal(session.Model, changed.Running);
    }

    [Fact]
    public async Task Send_ThrowsWhenTheAiFails()
    {
        PromptSession session = Session(Record());
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Events(Event(PromptEngineEventKind.Reply, "partial"), Event(PromptEngineEventKind.Failed, "broken")));

        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => session.Request("hi"));
        await recorder.Until(values => values.OfType<PromptFailureEvent>().Any());
        List<string> replies = [.. recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text)];

        Assert.Equal("broken", exception.Message);
        Assert.Equal(["partial"], replies);
    }

    [Fact]
    public async Task ADirectRequest_WhileAnotherIsRunning_ThrowsAStateExceptionAndLeavesTheFirstAlone()
    {
        PromptSession session = Session(Record());
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() => Blocked(release.Task, () => Interlocked.Increment(ref started)));

        Task<List<string>> first = session.Messages("one");
        while (Volatile.Read(ref started) == 0 && !first.IsCompleted)
        {
            await Task.Delay(10);
        }

        await PromptAssert.Fails(PromptFailureKind.WrongState, () => session.Messages("two"), "session_busy");

        Assert.Equal(PromptSessionState.Responding, session.State);
        release.SetResult();
        await first;
        Assert.Equal(1, started);
        Assert.Equal(PromptSessionState.Waiting, session.State);
    }

    [Fact]
    public void Settings_CanBeChangedAndReadBack()
    {
        PromptSession session = Session(Record());

        session.Configuration.Model = PromptCapability.Strong;
        session.Configuration.Effort = PromptEffort.Low;

        Assert.Equal((PromptCapability.Strong, PromptEffort.Low), (session.Configuration.Model.Capability, session.Configuration.Effort.Effort!.Value));
        store.Verify(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Settings_RejectValuesThatAreNotDefined()
    {
        PromptSession session = Session(Record());

        Assert.Throws<ArgumentOutOfRangeException>(() => session.Configuration.Model = (PromptCapability)99);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Configuration.Effort = (PromptEffort)99);
        Assert.Equal((PromptCapability.Balanced, PromptEffort.High), (session.Configuration.Model.Capability, session.Configuration.Effort.Effort!.Value));
    }

    private PromptSession Persistent(PromptSessionRecord? record = null)
    {
        engine.SetupGet(mock => mock.CanPersist).Returns(true);
        engine.Setup(mock => mock.CreatePersistentStart(It.Is<PromptEngineStart>(start => start.ApiKey == null))).Returns(new ProcessStartInfo("tool"));
        runner.Setup(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>())).Returns(process.Object);
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "once")));
        process.SetupGet(mock => mock.IsRunning).Returns(true);
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "kept"), Event(PromptEngineEventKind.Finished)));
        PromptSession session = Session(record ?? Record());
        return session;
    }

    // A kept process whose work the test says one event at a time, and that takes what is steered into it.
    private (PromptSession Session, Channel<PromptEngineEvent> Work, ConcurrentQueue<PromptInput> Sent, ConcurrentQueue<PromptInput> Steered) Working(ManualTime time, TimeSpan? interval)
    {
        Channel<PromptEngineEvent> work = Channel.CreateUnbounded<PromptEngineEvent>();
        ConcurrentQueue<PromptInput> sent = new();
        ConcurrentQueue<PromptInput> steered = new();
        _ = Persistent();
        engine.SetupGet(mock => mock.ReadsReminders).Returns(true);
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns((PromptInput input, CancellationToken cancellation) =>
        {
            sent.Enqueue(input);
            return work.Reader.ReadAllAsync(cancellation);
        });
        process.Setup(mock => mock.Steer(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).ReturnsAsync((PromptInput input, CancellationToken _) =>
        {
            steered.Enqueue(input);
            return true;
        });
        PromptSession session = Session(Record() with { StatusInterval = interval }, time: time);
        return (session, work, sent, steered);
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 1000 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task Send_WhenNothingIsSaidForTheStatusInterval_SendsANoteThatCountsAgainFromEveryMessage()
    {
        ManualTime time = new();
        (PromptSession session, Channel<PromptEngineEvent> work, ConcurrentQueue<PromptInput> sent, ConcurrentQueue<PromptInput> steered) = Working(time, TimeSpan.FromMinutes(5));
        ConcurrentQueue<PromptEvent> seen = new();
        using IDisposable watching = session.Watch(seen.Enqueue);
        await session.Send("hi");
        await Until(() => !sent.IsEmpty);

        time.Advance(TimeSpan.FromMinutes(4));
        work.Writer.TryWrite(Event(PromptEngineEventKind.Reply, "halfway"));
        await Until(() => seen.OfType<PromptMessageEvent>().Any());
        time.Advance(TimeSpan.FromMinutes(4));
        Assert.Empty(steered);
        time.Advance(TimeSpan.FromMinutes(1));
        await Until(() => !steered.IsEmpty);
        time.Advance(TimeSpan.FromMinutes(20));

        PromptInput note = Assert.Single(steered);
        Assert.True(note.IsDiscardable);
        Assert.Empty(note.Text);
        Assert.Contains("status update", Assert.Single(note.Notes), StringComparison.Ordinal);

        work.Writer.TryWrite(Event(PromptEngineEventKind.Read, note.Id!));
        work.Writer.TryWrite(Event(PromptEngineEventKind.Reply, "nearly"));
        await Until(() => seen.OfType<PromptMessageEvent>().Count() == 2);
        time.Advance(TimeSpan.FromMinutes(5));
        await Until(() => steered.Count == 2);

        work.Writer.TryWrite(Event(PromptEngineEventKind.Finished));
        work.Writer.Complete();
        await Idle(session);
        time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(2, steered.Count);
    }

    [Fact]
    public async Task Send_WithoutAStatusInterval_SendsNoNote()
    {
        ManualTime time = new();
        (PromptSession session, Channel<PromptEngineEvent> work, ConcurrentQueue<PromptInput> sent, ConcurrentQueue<PromptInput> steered) = Working(time, null);
        await session.Send("hi");
        await Until(() => !sent.IsEmpty);

        time.Advance(TimeSpan.FromHours(1));

        Assert.Empty(steered);
        work.Writer.TryWrite(Event(PromptEngineEventKind.Finished));
        work.Writer.Complete();
        await Idle(session);
    }

    private async Task Idle(PromptSession session)
    {
        for (int attempt = 0; attempt < 500 && session.State != PromptSessionState.Waiting; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(PromptSessionState.Waiting, session.State);
    }

    private async Task Eventually(Action check)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                check();
                return;
            }
            catch (MockException)
            {
                await Task.Delay(20);
            }
        }

        check();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Request_WhenTheKeptProcessFailsToTakeThePrompt_IsGivenToANewOneOnlyWhenItHadDied(bool hasDied)
    {
        PromptSession session = Persistent();
        Mock<IPromptProcess> second = new();
        second.SetupGet(mock => mock.IsRunning).Returns(true);
        second.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "again"), Event(PromptEngineEventKind.Finished)));
        runner.Setup(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>())).Returns(new Queue<IPromptProcess>([process.Object, second.Object]).Dequeue);
        process.SetupGet(mock => mock.IsRunning).Returns(true);
        process.SetupSequence(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>()))
            .Returns(Events(Event(PromptEngineEventKind.Reply, "kept"), Event(PromptEngineEventKind.Finished)))
            .Returns(Failing());
        await session.Request("one");
        process.SetupGet(mock => mock.HasDied).Returns(hasDied);
        process.SetupGet(mock => mock.IsRunning).Returns(() => process.Invocations.Count(call => call.Method.Name == nameof(IPromptProcess.Run)) < 2);

        if (hasDied)
        {
            Assert.Equal("again", await session.Request("two"));
        }
        else
        {
            await Assert.ThrowsAsync<PromptException>(() => session.Request("two"));
            second.Verify(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>()), Times.Never());
        }
    }

    [Fact]
    public async Task Send_WhenTheKeptProcessDiedBetweenPrompts_StartsANewOneAndRunsThePromptThereOnce()
    {
        PromptSession session = Persistent();
        Mock<IPromptProcess> second = new();
        second.SetupGet(mock => mock.IsRunning).Returns(true);
        second.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "again"), Event(PromptEngineEventKind.Finished)));
        runner.Setup(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>())).Returns(new Queue<IPromptProcess>([process.Object, second.Object]).Dequeue);
        bool dead = false;
        process.SetupGet(mock => mock.IsRunning).Returns(() => !dead);
        int runs = 0;
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns(() =>
        {
            if (Interlocked.Increment(ref runs) == 1)
            {
                return Events(Event(PromptEngineEventKind.Reply, "kept"), Event(PromptEngineEventKind.Finished));
            }

            dead = true;
            return Events(Event(PromptEngineEventKind.Failed, "Fake stopped."));
        });

        await session.Messages("one");
        List<string> replies = await session.Messages("two");

        Assert.Equal(["again"], replies);
        process.Verify(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        second.Verify(mock => mock.Run(It.Is<PromptInput>(input => input.Text == "two"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Send_WhenTheKeptProcessFailsAPromptAndStaysAlive_ReportsTheFailureWithoutTryingAgain()
    {
        PromptSession session = Persistent();
        int runs = 0;
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns(() => Interlocked.Increment(ref runs) == 1
            ? Events(Event(PromptEngineEventKind.Reply, "kept"), Event(PromptEngineEventKind.Finished))
            : Events(Event(PromptEngineEventKind.Failed, "Invalid API key")));
        await session.Messages("one");

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => session.Messages("two"));

        Assert.Equal("Invalid API key", exception.Message);
        process.Verify(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Send_WhenPersistent_KeepsOneProcessForEveryPrompt()
    {
        PromptSession session = Persistent();

        Assert.Equal(["kept"], await session.Messages("one"));
        Assert.Equal(["kept"], await session.Messages("two"));

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Once);
        process.Verify(mock => mock.Run(It.Is<PromptInput>(turn => turn.Text == "one"), It.IsAny<CancellationToken>()), Times.Once);
        process.Verify(mock => mock.Run(It.Is<PromptInput>(turn => turn.Text == "two"), It.IsAny<CancellationToken>()), Times.Once);
        process.Verify(mock => mock.Stop(), Times.Never);
        process.Verify(mock => mock.DisposeAsync(), Times.Never);
        runner.Verify(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Send_WhenPersistent_StartsTheProcessFromTheCurrentRecord()
    {
        PromptSession session = Persistent(Record("abc"));

        await session.Messages("one");

        engine.Verify(mock => mock.CreatePersistentStart(It.Is<PromptEngineStart>(start => start.AiSessionId == "abc" && start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Once);
    }

    [Theory]
    [InlineData("instructions")]
    [InlineData("servers")]
    public async Task Send_WhenPersistentAndASettingTheToolIsStartedWithChanged_StartsANewProcess(string setting)
    {
        PromptSession session = Persistent();
        await session.Messages("one");

        switch (setting)
        {
            case "instructions":
                session.Configuration.Instructions = "Be brief.";
                break;
            default:
                session.Transient.McpServers["db"] = PromptMcpServer.Http("https://example.com/mcp");
                break;
        }

        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(2));
        process.Verify(mock => mock.Stop(), Times.Once);
        process.Verify(mock => mock.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task Send_WhenPersistentAndTheModelOrTheEffortChanged_KeepsTheProcessAndGivesTheChangeToItWithThePrompt()
    {
        PromptSession session = Persistent();
        await session.Messages("one");

        session.Configuration.Model = PromptCapability.Strong;
        session.Configuration.Effort = PromptEffort.Max;
        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Once);
        process.Verify(mock => mock.Run(It.Is<PromptInput>(turn => turn.Text == "one" && turn.Model == "sonnet" && turn.Settings["effort"] == "high"), It.IsAny<CancellationToken>()), Times.Once);
        process.Verify(mock => mock.Run(It.Is<PromptInput>(turn => turn.Text == "two" && turn.Model == "opus" && turn.Settings["effort"] == "max"), It.IsAny<CancellationToken>()), Times.Once);
        process.Verify(mock => mock.Stop(), Times.Never);
        process.Verify(mock => mock.DisposeAsync(), Times.Never);
    }

    [Fact]
    public async Task Configure_AppliesSeveralChangesTogetherAndRestartsTheProcessOnce()
    {
        PromptSession session = Persistent();
        await session.Messages("one");

        session.Configuration.Instructions = "Be brief.";
        session.Transient.McpServers["db"] = PromptMcpServer.Http("https://example.com/mcp");
        await Eventually(() => process.Verify(mock => mock.Stop(), Times.Once));
        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(2));
        process.Verify(mock => mock.Stop(), Times.Once);
        process.Verify(mock => mock.DisposeAsync(), Times.Once);
        Assert.Equal("Be brief.", session.Configuration.Instructions);
    }

    [Fact]
    public async Task Configure_WithNothingChanged_KeepsTheProcess()
    {
        PromptSession session = Persistent();
        await session.Messages("one");

        session.Configuration.Model = session.Configuration.Model.Capability;
        await Task.Delay(100);
        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Once);
        process.Verify(mock => mock.Stop(), Times.Never);
        process.Verify(mock => mock.DisposeAsync(), Times.Never);
    }

    [Fact]
    public async Task Configure_EndsAStaleProcessWithoutWaitingForTheNextPrompt()
    {
        PromptSession session = Persistent();
        await session.Messages("one");

        session.Configuration.Instructions = "Be brief.";

        await Eventually(() => process.Verify(mock => mock.DisposeAsync(), Times.Once));
        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Once);
    }

    [Fact]
    public async Task Send_WhenPersistentAndTheProcessEnded_StartsANewProcess()
    {
        PromptSession session = Persistent();
        await session.Messages("one");
        process.SetupGet(mock => mock.IsRunning).Returns(false);

        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Send_WhenPersistentButTheToolCannotStayAlive_StartsAProcessPerPrompt()
    {
        PromptSession session = Persistent();
        engine.SetupGet(mock => mock.CanPersist).Returns(false);

        Assert.Equal(["once"], await session.Messages("one"));

        runner.Verify(mock => mock.Open(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Never);
    }

    [Theory]
    [InlineData("finish")]
    [InlineData("dispose")]
    [InlineData("dispose and wait")]
    public async Task Closing_LetsAnIdleProcessExitByItselfAndRefusesFurtherPrompts(string closing)
    {
        PromptSession session = Persistent();
        await session.Messages("one");

        switch (closing)
        {
            case "finish":
                await session.Finish();
                break;
            case "dispose":
                session.Dispose();
                break;
        }

        await session.DisposeAsync();
        await session.DisposeAsync();
        session.Dispose();

        process.Verify(mock => mock.Stop(), Times.Never);
        process.Verify(mock => mock.DisposeAsync(), Times.Once);
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.Messages("two"));
    }

    private JsonElement Schema(string json = """{"type":"object"}""")
        => JsonDocument.Parse(json).RootElement;

    [Fact]
    public async Task Send_WithASchema_StartsTheProcessWithTheFormattedSchema()
    {
        PromptSession session = Session(Record());
        engine.Setup(mock => mock.FormatSchema(It.IsAny<JsonElement>())).Returns("""{"formatted":true}""");
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "{}")));

        Assert.Equal(["{}"], await session.Messages("hi", new PromptRequestOptions { Schema = Schema() }));

        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema != null && start.Schema.Value.GetRawText() == """{"formatted":true}""" && start.OffersOnlyRespond())), Times.Once);
    }

    [Fact]
    public async Task Send_WithoutASchema_StartsTheProcessWithoutOne()
    {
        PromptSession session = Session(Record());
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events());

        await session.Messages("hi");

        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Once);
        engine.Verify(mock => mock.FormatSchema(It.IsAny<JsonElement>()), Times.Never);
    }

    [Theory]
    [InlineData("""{"type":"array"}""")]
    [InlineData("""{"type":["object","null"]}""")]
    [InlineData("""{"properties":{}}""")]
    [InlineData("""[]""")]
    [InlineData("\"text\"")]
    public async Task Send_WithASchemaThatIsNotAnObject_ThrowsBeforeStartingAnything(string json)
    {
        PromptSession session = Session(Record());

        await Assert.ThrowsAsync<ArgumentException>(() => session.Messages("hi", new PromptRequestOptions { Schema = Schema(json) }));

        runner.Verify(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Send_WithTheDefaultSchema_Throws()
    {
        PromptSession session = Session(Record());

        await Assert.ThrowsAsync<ArgumentException>(() => session.Messages("hi", new PromptRequestOptions { Schema = default(JsonElement) }));
    }

    [Fact]
    public async Task Send_WhenPersistent_KeepsTheProcessWhileTheSchemaStaysTheSame()
    {
        PromptSession session = Persistent();
        engine.Setup(mock => mock.FormatSchema(It.IsAny<JsonElement>())).Returns((JsonElement schema) => schema.GetRawText());

        // A schema is checked, so the answer has to be one that follows it.
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "{}"), Event(PromptEngineEventKind.Finished)));
        await session.Messages("one", new PromptRequestOptions { Schema = Schema("""{"type":"object","a":1}""") });
        await session.Messages("two", new PromptRequestOptions { Schema = Schema("""{"type":"object","a":1}""") });

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Once);
        engine.Verify(mock => mock.CreatePersistentStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema != null && start.Schema.Value.GetRawText() == """{"type":"object","a":1}""" && start.OffersOnlyRespond())), Times.Once);
    }

    [Fact]
    public async Task Send_WhenPersistentAndTheSchemaChanges_StartsANewProcess()
    {
        PromptSession session = Persistent();
        engine.Setup(mock => mock.FormatSchema(It.IsAny<JsonElement>())).Returns((JsonElement schema) => schema.GetRawText());

        // A schema is checked, so the answer has to be one that follows it.
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "{}"), Event(PromptEngineEventKind.Finished)));
        await session.Messages("one", new PromptRequestOptions { Schema = Schema("""{"type":"object","a":1}""") });
        await session.Messages("two", new PromptRequestOptions { Schema = Schema("""{"type":"object","a":2}""") });
        await session.Messages("three");
        await session.Messages("four");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(3));
        process.Verify(mock => mock.Stop(), Times.Exactly(2));
        engine.Verify(mock => mock.CreatePersistentStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Exactly(1));
    }

    private void SetTools(PromptSession session, params PromptTool[] tools)
    {
        session.Transient.Tools.Clear();

        foreach (PromptTool tool in tools)
        {
            session.Transient.Tools.Add(tool);
        }
    }

    private PromptTool Tool(string name)
        => new() { Name = name, Description = name, InputSchema = Schema(), Handler = (_, _) => Task.FromResult<PromptToolResult>("ok") };

    private Mock<IPromptToolServer> Server(string url = "http://127.0.0.1:1/mcp")
    {
        Mock<IPromptToolServer> server = new();
        server.SetupGet(mock => mock.Endpoint).Returns(new ToolEndpoint { Url = url, Token = "t", Names = [] });
        return server;
    }

    [Fact]
    public async Task Prompt_TakesAStringAsTextAndATypedInputAsJson()
    {
        PromptSession session = Session(Record());
        Plain();

        await session.Request("plain text");
        await session.Send<object>("typed as object");
        await Idle(session);
        await session.Send(new Question("rate", [], Level.High));
        await Idle(session);

        runner.Verify(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "plain text", It.IsAny<CancellationToken>()), Times.Once);
        runner.Verify(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "typed as object", It.IsAny<CancellationToken>()), Times.Once);
        runner.Verify(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), """{"task":"rate","items":[],"level":"High"}""", It.IsAny<CancellationToken>()), Times.Once);
    }

    private void Plain()
        => runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events());

    [Fact]
    public void Tools_AreEmptyUntilSet()
    {
        PromptSession session = Session(Record());
        PromptTool tool = Tool("alpha");

        Assert.Empty(session.Transient.Tools);
        SetTools(session, tool);
        Assert.Equal([tool], session.Transient.Tools);
    }

    [Theory]
    [InlineData("generate_image")]
    [InlineData("Generate_Image")]
    public void Tools_RejectTheNameOfTheImageTool(string name)
        => Assert.Throws<ArgumentException>(() => Session(Record()).Transient.Tools.Add(Tool(name)));

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("dot.ted")]
    [InlineData("ünï")]
    public void Tools_RejectAnInvalidName(string name)
        => Assert.Throws<ArgumentException>(() => Session(Record()).Transient.Tools.Add(Tool(name)));

    [Fact]
    public void Tools_RejectATooLongName()
        => Assert.Throws<ArgumentException>(() => Session(Record()).Transient.Tools.Add(Tool(new string('a', 65))));

    [Fact]
    public void Tools_RejectDuplicateNames()
    {
        PromptSession session = Session(Record());
        SetTools(session, Tool("alpha"));

        Assert.Throws<ArgumentException>(() => SetTools(session, Tool("beta"), Tool("beta")));
        Assert.Single(session.Transient.Tools);
    }

    [Fact]
    public async Task Send_WithoutTools_ServesOnlyTheRespondTool()
    {
        PromptSession session = Session(Record());
        Plain();

        await session.Messages("hi");

        Served();
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Once);
    }

    [Fact]
    public async Task Send_WithTools_OffersThemThroughAServerThatLastsAcrossPrompts()
    {
        PromptSession session = Session(new PromptSessionRecordBuilder().Build(engine.Object));
        Mock<IPromptToolServer> server = Server();
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(server.Object);
        Plain();
        SetTools(session, Tool("alpha"), Tool("beta"));

        await session.Messages("one");
        await session.Messages("two");

        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Select(tool => tool.Name).Where(name => !everyday.Contains(name)).SequenceEqual(new[] { "alpha", "beta", "respond" })), It.IsAny<IPromptToolCalls?>()), Times.Once);
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.Reaches(server.Object.Endpoint))), Times.Exactly(2));
        server.Verify(mock => mock.DisposeAsync(), Times.Never);
    }

    [Fact]
    public async Task Send_WhenTheToolsChange_ReplacesTheServer()
    {
        PromptSession session = Session(new PromptSessionRecordBuilder().Build(engine.Object));
        Mock<IPromptToolServer> first = Server("http://127.0.0.1:1/mcp");
        Mock<IPromptToolServer> second = Server("http://127.0.0.1:2/mcp");
        toolHost.SetupSequence(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(first.Object).Returns(second.Object);
        Plain();
        SetTools(session, Tool("alpha"));
        await session.Messages("one");

        SetTools(session, Tool("beta"));
        await session.Messages("two");

        first.Verify(mock => mock.DisposeAsync(), Times.Once);
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.Reaches(second.Object.Endpoint))), Times.Once);
    }

    [Fact]
    public async Task Send_WithAToolThatIsOnlyBuiltAnew_KeepsTheServerAndGivesItTheNewHandler()
    {
        PromptSession session = Session(new PromptSessionRecordBuilder().Build(engine.Object));
        Mock<IPromptToolServer> server = Server();
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(server.Object);
        Plain();
        SetTools(session, Tool("alpha"));
        await session.Messages("one");
        PromptTool rebuilt = Tool("alpha") with { Handler = (_, _) => Task.FromResult<PromptToolResult>("rebuilt") };

        SetTools(session, rebuilt);
        await session.Messages("two");
        await session.Messages("three");

        toolHost.Verify(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>()), Times.Once);
        server.Verify(mock => mock.Replace(It.Is<IReadOnlyList<PromptTool>>(tools => tools.Any(tool => tool.Name == "alpha" && tool.Handler(new PromptToolCall { Arguments = default }, default).Result.Text == "rebuilt"))), Times.Once);
        server.Verify(mock => mock.DisposeAsync(), Times.Never);
    }

    [Theory]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"#/$defs/none"}}}""")]
    [InlineData("""{"type":"object","properties":{"a":{"type":1}}}""")]
    [InlineData("[]")]
    public void Tools_WithASchemaThatCannotBeChecked_AreRefusedWhenAdded(string schema)
    {
        PromptSession session = Session(Record());

        ArgumentException exception = Assert.Throws<ArgumentException>(() => session.Transient.Tools.Add(Tool("alpha") with { InputSchema = Schema(schema) }));

        Assert.Contains("'alpha'", exception.Message, StringComparison.Ordinal);
        Assert.Empty(session.Transient.Tools);
    }

    [Fact]
    public async Task AWatcherThatThrows_IsLoggedAndKeepsGettingEvents()
    {
        ListLogger logger = new();
        PromptSession session = new(Record(), null, store.Object, provider.Object, engine.Object, runner.Object, toolHost.Object, libraryTools.Object, opener.Object, logger);
        int calls = 0;
        using IDisposable watch = session.Watch(_ =>
        {
            calls++;
            throw new InvalidOperationException("bad watcher");
        });
        Plain();

        await session.Request("one");

        Assert.True(calls >= 2);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message == $"A watcher of session {session.Id} threw." && entry.Exception?.Message == "bad watcher");
    }

    [Fact]
    public async Task Send_WhenTheToolsAreRemoved_ReplacesTheServerWithOneThatOffersOnlyTheRespondTool()
    {
        PromptSession session = Session(new PromptSessionRecordBuilder().Build(engine.Object));
        Mock<IPromptToolServer> server = Server();
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(server.Object);
        Plain();
        SetTools(session, Tool("alpha"));
        await session.Messages("one");

        SetTools(session);
        await session.Messages("two");

        server.Verify(mock => mock.DisposeAsync(), Times.Once);
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Exactly(2));
    }

    [Fact]
    public async Task DisposeAsync_StopsTheToolServer()
    {
        PromptSession session = Session(new PromptSessionRecordBuilder().Build(engine.Object));
        Mock<IPromptToolServer> server = Server();
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(server.Object);
        Plain();
        SetTools(session, Tool("alpha"));
        await session.Messages("one");

        await session.DisposeAsync();

        server.Verify(mock => mock.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task DisposeAsync_WhenOnePartFails_StillEndsTheOthersAndLetsTheLockGoLast()
    {
        List<string> order = [];
        Mock<IPromptSessionLock> hold = new();
        hold.Setup(mock => mock.End()).Callback(() => order.Add("ending"));
        hold.Setup(mock => mock.Dispose()).Callback(() => order.Add("released"));
        PromptSession session = Session(new PromptSessionRecordBuilder().Build(engine.Object), hold: hold.Object);
        Mock<IPromptToolServer> server = Server();
        server.Setup(mock => mock.DisposeAsync()).Callback(() => order.Add("server")).Throws(new InvalidOperationException("stuck"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(server.Object);
        store.Setup(mock => mock.Find(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptSessionLink { LastLoaded = TestModels.Loaded, Id = Guid.NewGuid(), Provider = PromptProvider.Claude, WorkingFolder = "/work" });
        Plain();
        await session.Messages("one");
        store.Setup(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>())).Callback(() => order.Add("saved")).Returns(Task.CompletedTask);
        session.Configuration.Instructions = "changed";

        await session.DisposeAsync();

        Assert.Equal(("ending", "released"), (order[0] == "saved" ? order[1] : order[0], order[^1]));
        Assert.Contains("server", order);
        Assert.Contains("saved", order);
    }

    [Fact]
    public async Task Send_WhenPersistent_KeepsTheProcessWhileTheToolsStayTheSameAndRestartsItWhenTheyChange()
    {
        PromptSession session = Persistent(new PromptSessionRecordBuilder().Build(engine.Object));
        toolHost.SetupSequence(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server("http://127.0.0.1:1/mcp").Object).Returns(Server("http://127.0.0.1:2/mcp").Object);
        SetTools(session, Tool("alpha"));

        await session.Messages("one");
        await session.Messages("two");
        SetTools(session, Tool("alpha"), Tool("beta"));
        await session.Messages("three");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(2));
        engine.Verify(mock => mock.CreatePersistentStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.HasEndpoint() && start.Servers[0].Url!.EndsWith(":2/mcp"))), Times.Once);
    }

    private PromptSession LibrarySession()
        => Session(new PromptSessionRecordBuilder().Build(engine.Object));

    private void Library(params PromptTool[] built)
        => libraryTools.Setup(mock => mock.Create(It.IsAny<IStore>())).Returns(built);

    private readonly string[] everyday = ["current_time", "tool_search", "delegate"];

    private void Served(params string[] names)
        => toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Select(tool => tool.Name).Where(name => !everyday.Contains(name)).SequenceEqual(names.Append("respond"))), It.IsAny<IPromptToolCalls?>()), Times.Once);

    [Fact]
    public void Tools_AreAddedToAndRemovedFromOneAtATimeAcrossConfigureCalls()
    {
        PromptSession session = Session(Record());
        PromptTool alpha = Tool("alpha");

        session.Transient.Tools.Add(alpha);
        session.Transient.Tools.Add(Tool("beta"));
        session.Transient.Tools.Remove(alpha);

        Assert.Equal(["beta"], session.Transient.Tools.Select(tool => tool.Name));
    }

    [Fact]
    public async Task Workspace_HasAnEmptySessionStorageAndTemporaryFolderThatAreLostWhenItIsDisposed()
    {
        PromptSession session = Session(Record());
        Assert.Empty(await session.Workspace.List(".liveai-session").ToListAsync());
        Assert.Empty(await session.Workspace.List(".liveai-temp").ToListAsync());

        await session.Workspace.WriteText(".liveai-session/notes/a.txt", "x");
        await session.Workspace.WriteText(".liveai-temp/b.txt", "y");
        Assert.Equal("x", await session.Workspace.ReadText(".liveai-session/notes/a.txt"));
        Assert.Equal("y", await session.Workspace.ReadText(".liveai-temp/b.txt"));
        await session.DisposeAsync();

        Assert.Empty(await session.Workspace.List(".liveai-session", true).ToListAsync());
        Assert.Empty(await session.Workspace.List(".liveai-temp", true).ToListAsync());
    }

    [Fact]
    public async Task Workspace_StaysValidAfterTheSystemAccessSettingChanges()
    {
        using TempFolder folder = new();
        PromptSession session = Session(Record() with { WorkspacePath = folder.Path, WorkingFolder = folder.Path });
        IStore files = session.Workspace;
        await files.WriteText("a.txt", "one");

        session.Configuration.IsSystemAccessAllowed = true;

        Assert.Equal("one", await files.ReadText("a.txt"));
        Assert.Equal("one", await File.ReadAllTextAsync(Path.Combine(folder.Path, "a.txt")));
    }

    [Fact]
    public async Task Send_BuildsTheFileToolsOverTheWorkspaceAndTheCacheAtTheCachePath()
    {
        PromptSession session = Session(Record());
        IStore? built = null;
        libraryTools.Setup(mock => mock.Create(It.IsAny<IStore>())).Returns((IStore store) =>
        {
            built = store;
            return [Tool("read_file")];
        });
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();
        await session.Workspace.WriteText(".liveai-session/a.txt", "cached");

        await session.Messages("one");

        Assert.IsType<MountedStore>(built);
        Assert.Equal("cached", await built!.ReadText(".liveai-session/a.txt"));
        Served("read_file");
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.HasEndpoint() && start.HasFiles() && start.HasWorkspace() && start.Instructions.Contains(".liveai-session"))), Times.Once);
    }

    [Fact]
    public async Task Send_WithAWorkspacePath_GivesTheFileToolsTheWorkspaceAndTellsTheAiSo()
    {
        using TempFolder folder = new();
        await File.WriteAllTextAsync(folder.Combine("a.txt"), "on disk");
        PromptSession session = Session(Record() with { WorkspacePath = folder.Path, WorkingFolder = folder.Path });
        IStore? built = null;
        libraryTools.Setup(mock => mock.Create(It.IsAny<IStore>())).Returns((IStore store) =>
        {
            built = store;
            return [Tool("read_file")];
        });
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();

        await session.Messages("one");

        Assert.Equal("on disk", await built!.ReadText("a.txt"));
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.HasEndpoint() && start.HasFiles() && start.HasWorkspace())), Times.Once);
    }

    [Fact]
    public async Task Move_ANewWorkspace_RebuildsTheFileTools()
    {
        using TempFolder first = new();
        using TempFolder second = new();
        PromptSession session = Session(Record() with { WorkspacePath = first.Path, WorkingFolder = first.Path });
        Library(Tool("read_file"));
        toolHost.SetupSequence(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server("http://127.0.0.1:1/mcp").Object).Returns(Server("http://127.0.0.1:2/mcp").Object);
        Plain();

        await session.Messages("one");
        await session.Messages("two");
        await session.Move(second.Path);
        await session.Messages("three");

        libraryTools.Verify(mock => mock.Create(It.IsAny<IStore>()), Times.Exactly(2));
        Assert.Equal(second.Path, session.WorkspacePath);
    }

    [Fact]
    public async Task WorkspacePath_IsWhereTheShellStartsAndTheAiIsToldSo()
    {
        using TempFolder folder = new();
        PromptSession session = Session(Record() with { WorkspacePath = folder.Path, WorkingFolder = folder.Path });
        Library(Tool("read_file"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();
        session.Configuration.IsShellAllowed = true;

        await session.Messages("one");

        libraryTools.Verify(mock => mock.CreateShell(folder.Path, It.IsAny<IPromptTasks>()), Times.Once);
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.HasEndpoint() && start.HasShell() && start.ShellInWorkspace())), Times.Once);
    }

    [Fact]
    public async Task Move_AnotherFolder_StartsTheShellThere()
    {
        using TempFolder first = new();
        using TempFolder second = new();
        PromptSession session = Session(Record() with { WorkspacePath = first.Path, WorkingFolder = first.Path });
        Library(Tool("read_file"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(() => Server().Object);
        Plain();
        session.Configuration.IsShellAllowed = true;
        await session.Messages("one");

        await session.Move(second.Path);
        await session.Messages("two");

        libraryTools.Verify(mock => mock.CreateShell(first.Path, It.IsAny<IPromptTasks>()), Times.Once);
        libraryTools.Verify(mock => mock.CreateShell(second.Path, It.IsAny<IPromptTasks>()), Times.Once);
    }

    [Fact]
    public async Task Send_SaysTheAiHasFileToolsEvenWithoutAWorkspace()
    {
        PromptSession session = LibrarySession();
        Library(Tool("read_file"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();

        await session.Messages("one");

        Served("read_file");
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.HasEndpoint() && start.HasFiles())), Times.Once);
    }

    [Fact]
    public async Task Tools_DoNotListTheLibraryFileToolsWhichAreServedInTheBackground()
    {
        PromptSession session = LibrarySession();
        Library(Tool("read_file"), Tool("write_file"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();
        SetTools(session, Tool("mine"));

        await session.Messages("one");

        Assert.Equal(["mine"], session.Transient.Tools.Select(tool => tool.Name));
        Served("read_file", "write_file", "mine");
    }

    private PromptAttachment Image(string name = "a.png", params byte[] content)
        => new() { Name = name, MediaType = "image/png", Content = content.Length == 0 ? new byte[] { 1, 2, 3 } : content };

    private void Accepting()
    {
        engine.Setup(mock => mock.Accepts("image/png")).Returns(true);
        engine.Setup(mock => mock.CreateAttachmentStart(It.Is<PromptEngineStart>(start => start.ApiKey == null))).Returns(new ProcessStartInfo("attached"));
        engine.Setup(mock => mock.Frame(It.IsAny<PromptInput>())).Returns((PromptInput turn) => $"FRAMED:{turn.Text}:{turn.Attachments.Count}");
    }

    [Fact]
    public async Task Send_WithAnImage_RunsTheAttachmentProcessWithTheFramedPrompt()
    {
        PromptSession session = Session(Record());
        Accepting();
        runner.Setup(mock => mock.Run(engine.Object, It.Is<ProcessStartInfo>(start => start.FileName == "attached"), "FRAMED:look:1", It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "seen")));

        Assert.Equal(["seen"], await session.Messages("look", new PromptRequestOptions { Attachments = [Image()] }));

        engine.Verify(mock => mock.CreateStart(It.IsAny<PromptEngineStart>()), Times.Never);
        engine.Verify(mock => mock.CreateAttachmentStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond() && start.Files.Count == 0)), Times.Once);
    }

    [Fact]
    public async Task Send_WithOnlyATextFile_PutsItIntoThePromptAndUsesTheOrdinaryProcess()
    {
        PromptSession session = Session(Record());
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "read")));
        PromptAttachment text = new() { Name = "n.txt", MediaType = "text/plain", Content = Encoding.UTF8.GetBytes("hello") };

        await session.Messages("go", new PromptRequestOptions { Attachments = [text] });

        runner.Verify(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "go\n\nAttached file \"n.txt\":\n```\nhello\n```", It.IsAny<CancellationToken>()), Times.Once);
        engine.Verify(mock => mock.CreateAttachmentStart(It.IsAny<PromptEngineStart>()), Times.Never);
    }

    [Fact]
    public async Task Send_ForAProviderThatNeedsFiles_WritesThemForTheLengthOfThePromptAndRemovesThem()
    {
        using TempFolder temp = new();
        PromptSession session = Session(Record() with { WorkingFolder = temp.Path });
        Accepting();
        engine.SetupGet(mock => mock.NeedsFiles).Returns(true);
        List<string> seen = [];
        engine.Setup(mock => mock.CreateAttachmentStart(It.Is<PromptEngineStart>(start => start.ApiKey == null))).Returns((PromptEngineStart given) =>
        {
            seen.AddRange(given.Files);
            return new ProcessStartInfo("attached");
        });
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "seen")));
        string? existedDuring = null;
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() =>
        {
            existedDuring = string.Join(",", seen.Select(file => $"{Path.GetFileName(file)}={File.ReadAllBytes(file).Length}"));
            return Events(Event(PromptEngineEventKind.Reply, "seen"));
        });

        await session.Messages("look", new PromptRequestOptions { Attachments = [Image("one.png", 1, 2, 3), Image("two.png", 9)] });

        Assert.Equal("attachment-0.png=3,attachment-1.png=1", existedDuring);
        Assert.All(seen, file => Assert.StartsWith(Path.GetTempPath(), file));
        Assert.All(seen, file => Assert.DoesNotContain(temp.Path, file));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
    }

    [Fact]
    public async Task Send_RemovesTheFilesAlsoWhenThePromptFailsOrIsCancelled()
    {
        using TempFolder temp = new();
        PromptSession session = Session(Record() with { WorkingFolder = temp.Path });
        Accepting();
        engine.SetupGet(mock => mock.NeedsFiles).Returns(true);
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Failed, "broke")));

        await Assert.ThrowsAsync<PromptException>(() => session.Messages("look", new PromptRequestOptions { Attachments = [Image()] }));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));

        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns((IPromptEngine _, ProcessStartInfo _, string _, CancellationToken token) => UntilCancelled(token));
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Messages("look", new PromptRequestOptions { Attachments = [Image()] }, cancellation: cancellation.Token));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
    }

    [Fact]
    public async Task Send_WithAnAttachmentTheProviderCannotTake_ThrowsBeforeAnythingIsStarted()
    {
        PromptSession session = Session(Record());
        engine.SetupGet(mock => mock.Identifier).Returns("Codex");
        PromptAttachment zip = new() { Name = "a.zip", MediaType = "application/zip", Content = new byte[] { 1 } };

        await PromptAssert.Fails(PromptFailureKind.Unsupported, () => session.Messages("look", new PromptRequestOptions { Attachments = [zip] }));
        await PromptAssert.Fails(PromptFailureKind.Unsupported, () => session.Messages("look", new PromptRequestOptions { Attachments = [Image()] }));

        runner.Verify(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        toolHost.Verify(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>()), Times.Never);
    }

    [Fact]
    public async Task Send_WhenPersistentWithAnImage_GivesTheImageToTheLiveProcess()
    {
        PromptSession session = Persistent();
        Accepting();
        PromptAttachment image = Image();
        process.Setup(mock => mock.Run(It.Is<PromptInput>(turn => turn.Text == "look" && turn.Attachments.Count == 1 && turn.Attachments[0] == image), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "seen"), Event(PromptEngineEventKind.Finished)));

        Assert.Equal(["seen"], await session.Messages("look", new PromptRequestOptions { Attachments = [image] }));

        process.Verify(mock => mock.Run(It.Is<PromptInput>(turn => turn.Text == "look"), It.IsAny<CancellationToken>()), Times.Once);
        runner.Verify(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task EnableShell_IsOffByDefaultAndOffersNothing()
    {
        PromptSession session = Session(Record());
        Plain();

        await session.Messages("one");

        Assert.False(session.Configuration.IsShellAllowed);
        Served();
        libraryTools.Verify(mock => mock.CreateShell(It.IsAny<string>(), It.IsAny<IPromptTasks>()), Times.Never);
    }

    [Fact]
    public async Task EnableShell_OffersTheShellToolBesideTheOthersWithoutListingItInTools()
    {
        PromptSessionRecord record = Record();
        PromptSession session = Session(record);
        Library(Tool("read_file"));
        Mock<IPromptToolServer> server = Server();
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(server.Object);
        Plain();
        session.Configuration.IsShellAllowed = true;
        session.Transient.Tools.Add(Tool("mine"));

        await session.Messages("one");
        await session.Messages("two");

        Served("read_file", "shell", "mine");
        libraryTools.Verify(mock => mock.CreateShell(record.WorkingFolder, It.IsAny<IPromptTasks>()), Times.Once);
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.HasEndpoint() && start.HasFiles() && start.HasShell())), Times.Exactly(2));
        Assert.Equal(["mine"], session.Transient.Tools.Select(tool => tool.Name));
        Assert.True(session.Configuration.IsShellAllowed);
    }

    [Fact]
    public async Task IsWebAllowed_IsOffByDefaultAndOffersNoWebTool()
    {
        PromptSession session = Session(Record());
        engine.Setup(mock => mock.Accepts("image/png")).Returns(false);
        Library(Tool("read_file"));
        Plain();

        await session.Messages("one");

        Assert.False(session.Configuration.IsWebAllowed);
        Served("read_file");
        libraryTools.Verify(mock => mock.CreateFetch(), Times.Never);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task TheImageTool_IsAlwaysOfferedToAnEngineThatCanBeShownImagesAndToNoOtherOne(bool engineTakesImages, bool offered)
    {
        PromptSession session = Session(Record());
        engine.Setup(mock => mock.Accepts("image/png")).Returns(engineTakesImages);
        libraryTools.Setup(mock => mock.CreateImage(It.IsAny<IStore>())).Returns(() => Tool("view_image"));
        Library(Tool("read_file"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();

        await session.Messages("one");

        string[] expected = [.. new[] { "read_file" }, .. offered ? ["view_image"] : Array.Empty<string>()];
        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Select(tool => tool.Name).Where(name => !everyday.Contains(name)).SequenceEqual(expected.Append("respond"))), It.IsAny<IPromptToolCalls?>()), Times.Once);
    }

    [Fact]
    public async Task EnableWeb_OffersTheFetchAndSearchToolsEvenWithoutFilesAndOnlyWhileItIsOn()
    {
        PromptSession session = Session(Record());
        libraryTools.Setup(mock => mock.CreateFetch()).Returns(() => Tool("fetch_url"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();
        session.Configuration.IsSystemAccessAllowed = true;
        session.Configuration.IsWebAllowed = true;

        await session.Messages("one");
        session.Configuration.IsWebAllowed = false;
        await session.Messages("two");

        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Select(tool => tool.Name).Where(name => !everyday.Contains(name)).SequenceEqual(new[] { "fetch_url", "download_url", "search_web", "respond" })), It.IsAny<IPromptToolCalls?>()), Times.Once);
        libraryTools.Verify(mock => mock.CreateFetch(), Times.Once);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task EnableWeb_KeepsTheWebToolsToThePublicInternetOnlyWithoutShellAndSystemAccess(bool shell, bool systemAccess, bool publicOnly)
    {
        PromptSession session = Session(Record());
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();
        session.Configuration.IsWebAllowed = true;
        session.Configuration.IsShellAllowed = shell;
        session.Configuration.IsSystemAccessAllowed = systemAccess;
        libraryTools.Setup(mock => mock.CreateShell(It.IsAny<string>(), It.IsAny<IPromptTasks>())).Returns(() => Tool("shell"));

        await session.Messages("one");

        libraryTools.Verify(mock => mock.CreatePublicFetch(), publicOnly ? Times.Once() : Times.Never());
        libraryTools.Verify(mock => mock.CreateFetch(), publicOnly ? Times.Never() : Times.Once());
    }

    [Fact]
    public async Task EnableWeb_InAConfinedWorkspaceOffersTheToolsThatReachThePublicInternetOnly()
    {
        Mock<IToolProcessStarter> starter = new();
        starter.Setup(mock => mock.Confines(It.IsAny<string>())).Returns(true);
        PromptSession session = Session(Record(), starter: starter.Object);
        libraryTools.Setup(mock => mock.CreatePublicFetch()).Returns(() => Tool("fetch_url"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();
        session.Configuration.IsWebAllowed = true;

        await session.Messages("one");

        libraryTools.Verify(mock => mock.CreatePublicFetch(), Times.Once);
        libraryTools.Verify(mock => mock.CreatePublicDownload(It.IsAny<IStore>(), It.IsAny<Func<long>>()), Times.Once);
        libraryTools.Verify(mock => mock.CreateFetch(), Times.Never);
        libraryTools.Verify(mock => mock.CreateDownload(It.IsAny<IStore>(), It.IsAny<Func<long>>()), Times.Never);
    }

    [Fact]
    public async Task TheTimeTheSearchOfToolsAndTheDelegationAreAlwaysOffered()
    {
        PromptSession session = Session(Record());
        Plain();

        await session.Messages("one");

        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Select(tool => tool.Name).SequenceEqual(new[] { "current_time", "tool_search", "delegate", "respond" })), It.IsAny<IPromptToolCalls?>()), Times.Once);
    }

    [Fact]
    public async Task TheTaskTools_AreOfferedWithTheDelegationAndTheShellAndGetTheBackgroundTasksOfTheSession()
    {
        PromptTool[] made = [Tool("task_wait"), Tool("task_output"), Tool("task_stop")];
        IPromptTasks? given = null;
        libraryTools.Setup(mock => mock.CreateTasks(It.IsAny<IPromptTasks>())).Callback<IPromptTasks>(tasks => given = tasks).Returns(made);
        PromptSession session = Session(Record());
        Plain();

        await session.Messages("one");

        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Select(tool => tool.Name).SequenceEqual(new[] { "current_time", "tool_search", "delegate", "task_wait", "task_output", "task_stop", "respond" })), It.IsAny<IPromptToolCalls?>()), Times.Once);
        libraryTools.Verify(mock => mock.CreateShell(It.IsAny<string>(), It.IsAny<IPromptTasks>()), Times.Never);
        libraryTools.Verify(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), given!, It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>()), Times.Once);
        libraryTools.Verify(mock => mock.CreateTasks(given!), Times.Once);
    }

    [Fact]
    public async Task TheShellAndTheDelegationShareOneSetOfBackgroundTasks()
    {
        List<IPromptTasks> seen = [];
        libraryTools.Setup(mock => mock.CreateShell(It.IsAny<string>(), It.IsAny<IPromptTasks>())).Callback<string, IPromptTasks>((_, tasks) => seen.Add(tasks)).Returns(() => Tool("shell"));
        libraryTools.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>())).Callback<Func<string, bool, string?, CancellationToken, Task<string>>, IPromptTasks, IReadOnlyList<PromptHelper>, bool>((_, tasks, _, _) => seen.Add(tasks)).Returns(() => Tool("delegate"));
        libraryTools.Setup(mock => mock.CreateTasks(It.IsAny<IPromptTasks>())).Callback<IPromptTasks>(tasks => seen.Add(tasks)).Returns([Tool("task_wait")]);
        PromptSession session = Session(Record());
        session.Configuration.IsShellAllowed = true;
        Plain();

        await session.Messages("one");

        Assert.Equal(3, seen.Count);
        Assert.Single(seen.Distinct());
    }

    [Fact]
    public async Task ImageGeneration_OffersTheImageToolWhileTheSessionAllowsItAndTheEnvironmentHasASetup()
    {
        FakeImageGenerator generator = new();
        libraryTools.Setup(mock => mock.CreateGenerateImage(It.IsAny<IStore>(), generator, It.IsAny<bool>())).Returns(() => Tool("generate_image"));
        Library(Tool("read_file"));
        Plain();
        PromptImageSetup setup = new LocalImageSetup { Models = PromptImageModels.All("checkpoint") };
        PromptSession session = Session(Record(), generators: _ => generator, images: setup);
        session.Configuration.IsImageGenerationAllowed = true;

        await session.Messages("one");

        Served("read_file", "generate_image");
        libraryTools.Verify(mock => mock.CreateGenerateImage(It.IsAny<IStore>(), generator, It.IsAny<bool>()), Times.Once);
    }

    [Fact]
    public async Task ImageGeneration_WithoutTheSwitchOrWithoutASetupInTheEnvironment_OffersNoImageTool()
    {
        libraryTools.Setup(mock => mock.CreateGenerateImage(It.IsAny<IStore>(), It.IsAny<IPromptImageGenerator>(), It.IsAny<bool>())).Returns(() => Tool("generate_image"));
        Library(Tool("read_file"));
        Plain();
        PromptImageSetup setup = new LocalImageSetup { Models = PromptImageModels.All("checkpoint") };
        PromptSession notAllowed = Session(Record(), generators: _ => new FakeImageGenerator(), images: setup);
        PromptSession noSetup = Session(Record(), generators: _ => new FakeImageGenerator());
        noSetup.Configuration.IsImageGenerationAllowed = true;

        await notAllowed.Messages("one");
        await noSetup.Messages("one");

        libraryTools.Verify(mock => mock.CreateGenerateImage(It.IsAny<IStore>(), It.IsAny<IPromptImageGenerator>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task ImageGeneration_WithASetupOfTheEnvironmentThatIsNotValid_FailsOnlyTheSessionThatAllowsIt()
    {
        libraryTools.Setup(mock => mock.CreateGenerateImage(It.IsAny<IStore>(), It.IsAny<IPromptImageGenerator>(), It.IsAny<bool>())).Returns(() => Tool("generate_image"));
        Library(Tool("read_file"));
        Plain();
        PromptImageSetup broken = new OpenAiImageSetup { ApiKey = " " };
        PromptSession allowed = Session(Record(), generators: _ => new FakeImageGenerator(), images: broken);
        allowed.Configuration.IsImageGenerationAllowed = true;
        PromptSession notAllowed = Session(Record(), generators: _ => new FakeImageGenerator(), images: broken);

        PromptException failure = await Assert.ThrowsAsync<PromptException>(() => allowed.Messages("one"));
        await notAllowed.Messages("one");

        Assert.Contains("image generation of the environment cannot be used", failure.Message, StringComparison.Ordinal);
        Assert.Equal((PromptFailureKind.Configuration, "invalid_setup"), (failure.Failure.Kind, failure.Failure.Code));
    }

    [Fact]
    public async Task ImageGeneration_SwitchedOffBetweenPrompts_RemovesTheTool()
    {
        FakeImageGenerator first = new();
        libraryTools.Setup(mock => mock.CreateGenerateImage(It.IsAny<IStore>(), It.IsAny<IPromptImageGenerator>(), It.IsAny<bool>())).Returns(() => Tool("generate_image"));
        Library(Tool("read_file"));
        Plain();
        PromptImageSetup setup = new LocalImageSetup { Models = PromptImageModels.All("a") };
        PromptSession session = Session(Record(), generators: _ => first, images: setup);
        session.Configuration.IsImageGenerationAllowed = true;
        await session.Messages("one");

        session.Configuration.IsImageGenerationAllowed = false;
        await session.Messages("three");

        libraryTools.Verify(mock => mock.CreateGenerateImage(It.IsAny<IStore>(), first, It.IsAny<bool>()), Times.Once);
        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Any(tool => tool.Name == "generate_image")), It.IsAny<IPromptToolCalls?>()), Times.Once);
        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Any(tool => tool.Name == "read_file") && !started.Any(tool => tool.Name == "generate_image")), It.IsAny<IPromptToolCalls?>()), Times.Once);
    }

    [Fact]
    public async Task EnableWeb_OffersTheLibrarysSearchBesidesFetchToAnEngineThatHasNoneOfItsOwn()
    {
        libraryTools.Setup(mock => mock.CreateFetch()).Returns(() => Tool("fetch_url"));
        PromptSession session = Session(Record());
        Plain();
        session.Configuration.IsSystemAccessAllowed = true;
        session.Configuration.IsWebAllowed = true;

        await session.Messages("one");

        Served("fetch_url", "download_url", "search_web");
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => !start.Search)), Times.Once);
    }

    [Fact]
    public async Task EnableWeb_WithAnEngineThatSearchesItself_AllowsItsSearchAndOffersOnlyFetch()
    {
        engine.SetupGet(mock => mock.NativeSearch).Returns(true);
        libraryTools.Setup(mock => mock.CreateFetch()).Returns(() => Tool("fetch_url"));
        PromptSession session = Session(Record());
        Plain();
        session.Configuration.IsSystemAccessAllowed = true;
        session.Configuration.IsWebAllowed = true;

        await session.Messages("one");

        Served("fetch_url", "download_url");
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.Search)), Times.Once);
        libraryTools.Verify(mock => mock.CreateSearch(It.IsAny<IPromptSearch?>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EnableWeb_WithASearchOfTheApplicationsOwn_SwitchesTheEnginesOffAndOffersTheTool(bool native)
    {
        engine.SetupGet(mock => mock.NativeSearch).Returns(native);
        libraryTools.Setup(mock => mock.CreateFetch()).Returns(() => Tool("fetch_url"));
        IPromptSearch search = Mock.Of<IPromptSearch>();
        PromptSession session = Session(Record());
        Plain();
        session.Configuration.IsSystemAccessAllowed = true;
        session.Configuration.IsWebAllowed = true;
        session.Transient.Search = search;

        await session.Messages("one");

        Served("fetch_url", "download_url", "search_web");
        libraryTools.Verify(mock => mock.CreateSearch(search), Times.Once);
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => !start.Search)), Times.Once);
    }

    [Fact]
    public async Task ASearchOfTheApplicationsOwn_IsNoSearchWhenTheWebIsNotAllowed()
    {
        PromptSession session = Session(Record());
        Plain();
        session.Transient.Search = Mock.Of<IPromptSearch>();

        await session.Messages("one");

        Served();
        libraryTools.Verify(mock => mock.CreateSearch(It.IsAny<IPromptSearch?>()), Times.Never);
    }

    [Fact]
    public async Task ASearchSetBetweenPrompts_RestartsAKeptProcess()
    {
        engine.SetupGet(mock => mock.NativeSearch).Returns(true);
        libraryTools.Setup(mock => mock.CreateFetch()).Returns(() => Tool("fetch_url"));
        PromptSession session = Persistent();
        session.Configuration.IsWebAllowed = true;
        await session.Messages("one");

        session.Transient.Search = Mock.Of<IPromptSearch>();
        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(2));
    }

    [Fact]
    public async Task EnableWeb_OffNeitherAllowsTheEnginesSearchNorOffersTheTools()
    {
        engine.SetupGet(mock => mock.NativeSearch).Returns(true);
        PromptSession session = Session(Record());
        Plain();

        await session.Messages("one");

        Assert.False(session.Configuration.IsWebAllowed);
        Served();
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => !start.Search)), Times.Once);
        libraryTools.Verify(mock => mock.CreateSearch(It.IsAny<IPromptSearch?>()), Times.Never);
        libraryTools.Verify(mock => mock.CreateFetch(), Times.Never);
    }

    [Fact]
    public async Task EnableWeb_ChangedBetweenPrompts_RestartsAKeptProcessOfAnEngineWhoseSearchIsAllowedWhenItStarts()
    {
        engine.SetupGet(mock => mock.NativeSearch).Returns(true);
        libraryTools.Setup(mock => mock.CreateFetch()).Returns(() => Tool("fetch_url"));
        PromptSession session = Persistent();
        await session.Messages("one");

        session.Configuration.IsWebAllowed = true;
        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(2));
        process.Verify(mock => mock.Stop(), Times.AtLeastOnce);
    }

    [Fact]
    public async Task Delegate_RunsTheTaskInAFreshHelperOfTheSameModelAndWorkspaceAndReturnsItsAnswer()
    {
        Func<string, bool, string?, CancellationToken, Task<string>>? run = null;
        libraryTools.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>())).Callback<Func<string, bool, string?, CancellationToken, Task<string>>, IPromptTasks, IReadOnlyList<PromptHelper>, bool>((given, _, _, _) => run = given).Returns(() => Tool("delegate"));
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record());
        PromptSession helper = Session(Record());
        PromptToolServiceOptions? created = null;
        provider.Setup(mock => mock.Create(It.IsAny<PromptToolServiceOptions?>(), It.IsAny<CancellationToken>())).Callback<PromptToolServiceOptions?, CancellationToken>((options, _) => created = options).ReturnsAsync(helper);
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "the helper found it"), Event(PromptEngineEventKind.Finished)));
        session.Configuration.Instructions = "Be brief.";
        await session.Messages("start");

        string answer = await run!("look into x", false, null, CancellationToken.None);

        Assert.Equal("the helper found it", answer);
        Assert.True(created!.IsTemporary);
        Assert.Equal((PromptCapability.Balanced, "/work"), (session.Configuration.Model.Capability, created!.WorkspacePath));
        Assert.Equal("Be brief.", helper.Configuration.Instructions);
        Assert.Contains("look into x", turns[^1].Text, StringComparison.Ordinal);
        Assert.Contains("delegated to you", turns[^1].Text, StringComparison.Ordinal);
        provider.Verify(mock => mock.Delete(helper.Id, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(PromptSessionState.Waiting, helper.State);
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => helper.Messages("again"));
    }

    [Fact]
    public async Task Delegate_GivesTheHelperNoDelegationOfItsOwn()
    {
        Func<string, bool, string?, CancellationToken, Task<string>>? run = null;
        libraryTools.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>())).Callback<Func<string, bool, string?, CancellationToken, Task<string>>, IPromptTasks, IReadOnlyList<PromptHelper>, bool>((given, _, _, _) => run = given).Returns(() => Tool("delegate"));
        Plain();
        PromptSession session = Session(Record());
        PromptSession helper = Session(Record());
        provider.Setup(mock => mock.Create(It.IsAny<PromptToolServiceOptions?>(), It.IsAny<CancellationToken>())).ReturnsAsync(helper);
        await session.Messages("start");

        await run!("task", false, null, CancellationToken.None);

        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Any(tool => tool.Name == "delegate")), It.IsAny<IPromptToolCalls?>()), Times.Once);
        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => !started.Any(tool => tool.Name == "delegate")), It.IsAny<IPromptToolCalls?>()), Times.Once);
    }

    [Fact]
    public async Task Delegate_WithTheContextShared_RunsTheTaskInAForkOfTheConversationThatIsThrownAway()
    {
        Func<string, bool, string?, CancellationToken, Task<string>>? run = null;
        libraryTools.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>())).Callback<Func<string, bool, string?, CancellationToken, Task<string>>, IPromptTasks, IReadOnlyList<PromptHelper>, bool>((given, _, _, _) => run = given).Returns(() => Tool("delegate"));
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record());
        PromptSession fork = Session(Record());
        opener.Setup(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>())).Returns(fork);
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Reply, "forked answer"), Event(PromptEngineEventKind.Finished)));
        await session.Messages("start");

        string answer = await run!("review the plan", true, null, CancellationToken.None);

        Assert.Equal("forked answer", answer);
        Assert.Contains("review the plan", turns[^1].Text, StringComparison.Ordinal);
        Assert.Contains("The request the other AI is working on now:\nstart", turns[^1].Text, StringComparison.Ordinal);
        Assert.Contains("continue its conversation", turns[^1].Text, StringComparison.Ordinal);
        provider.Verify(mock => mock.Delete(fork.Id, It.IsAny<CancellationToken>()), Times.Once);
        provider.Verify(mock => mock.Create(It.IsAny<PromptToolServiceOptions?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Delegate_WhenTheHelperFails_FailsTheCallWithItsReasonAndStillRemovesTheHelper()
    {
        Func<string, bool, string?, CancellationToken, Task<string>>? run = null;
        libraryTools.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>())).Callback<Func<string, bool, string?, CancellationToken, Task<string>>, IPromptTasks, IReadOnlyList<PromptHelper>, bool>((given, _, _, _) => run = given).Returns(() => Tool("delegate"));
        Plain();
        PromptSession session = Session(Record());
        PromptSession helper = Session(Record());
        provider.Setup(mock => mock.Create(It.IsAny<PromptToolServiceOptions?>(), It.IsAny<CancellationToken>())).ReturnsAsync(helper);
        await session.Messages("start");
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(Event(PromptEngineEventKind.Failed, "the helper broke")));

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => run!("task", false, null, CancellationToken.None));

        Assert.Equal("the helper broke", exception.Message);
        provider.Verify(mock => mock.Delete(helper.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Delegate_WhenTheHelperFails_StillCountsWhatItUsed()
    {
        Func<string, bool, string?, CancellationToken, Task<string>>? run = null;
        libraryTools.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>())).Callback<Func<string, bool, string?, CancellationToken, Task<string>>, IPromptTasks, IReadOnlyList<PromptHelper>, bool>((given, _, _, _) => run = given).Returns(() => Tool("delegate"));
        Plain();
        PromptSession session = Session(Record());
        PromptSession helper = Session(Record());
        provider.Setup(mock => mock.Create(It.IsAny<PromptToolServiceOptions?>(), It.IsAny<CancellationToken>())).ReturnsAsync(helper);
        await session.Messages("start");
        PromptUsage before = session.Usage;
        PromptUsage used = new() { InputTokens = 3, OutputTokens = 2 };
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events(new PromptEngineEvent { Kind = PromptEngineEventKind.Event, Event = new PromptUsageEvent { Usage = used } }, Event(PromptEngineEventKind.Failed, "the helper broke")));

        await Assert.ThrowsAsync<PromptException>(() => run!("task", false, null, CancellationToken.None));

        Assert.Equal(before.Plus(used), session.Usage);
    }

    [Fact]
    public async Task Delegate_ToAChoice_RunsOnTheServiceOfItsSetupWithItsModelAndEffortAndRemovesItThere()
    {
        Func<string, bool, string?, CancellationToken, Task<string>>? run = null;
        CaptureDelegate(given => run = given);
        Plain();
        PromptSession session = Session(Record());
        PromptSession helper = Session(Record());
        CodexSetup setup = new() { WorkspacePath = "/ignored" };
        Mock<IPromptToolService> other = new();
        PromptToolServiceOptions? created = null;
        other.Setup(mock => mock.Create(It.IsAny<PromptToolServiceOptions?>(), It.IsAny<CancellationToken>())).Callback<PromptToolServiceOptions?, CancellationToken>((options, _) => created = options).ReturnsAsync(helper);
        provider.Setup(mock => mock.Route(setup, null)).Returns(new PromptHelperRoute(other.Object, setup with { ApiKey = "filled" }, "filled"));
        session.Configuration.Helpers = [new() { Name = "reviewer", Description = "Checks", Setup = setup, Model = PromptCapability.Max, Effort = PromptEffort.Low }];
        await session.Messages("start");

        await run!("task", false, "REVIEWER", CancellationToken.None);

        Assert.Equal(("filled", "/work", "filled"), (created!.ApiKey, created.WorkspacePath, ((CodexSetup)created.Setup!).ApiKey));
        Assert.Equal((PromptCapability.Max, PromptEffort.Low), (helper.Configuration.Model.Capability, helper.Configuration.Effort.Effort));
        Assert.Empty(helper.Configuration.Helpers);
        other.Verify(mock => mock.Delete(helper.Id, It.IsAny<CancellationToken>()), Times.Once);
        provider.Verify(mock => mock.Delete(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Delegate_SharingTheContextWithAChoiceOfAnotherProvider_StartsAHelperOfThatProvider()
    {
        Func<string, bool, string?, CancellationToken, Task<string>>? run = null;
        CaptureDelegate(given => run = given);
        Plain();
        PromptSession session = Session(Record());
        CodexSetup setup = new();
        Mock<IPromptEngine> foreign = new();
        foreign.SetupGet(mock => mock.Provider).Returns(PromptProvider.Local);
        Mock<IPromptToolService> other = new();
        other.SetupGet(mock => mock.Engine).Returns(foreign.Object);
        provider.Setup(mock => mock.Route(setup, null)).Returns(new PromptHelperRoute(other.Object, setup, null));
        session.Configuration.Helpers = [new() { Name = "reviewer", Description = "Checks", Setup = setup }];
        await session.Messages("start");

        // The mock makes no session, so the call fails once the helper was asked for.
        await Assert.ThrowsAsync<InvalidOperationException>(() => run!("task", true, "reviewer", CancellationToken.None));

        other.Verify(mock => mock.Create(It.Is<PromptToolServiceOptions?>(options => options!.Setup == setup), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(PromptDelegation.Open, "nobody")]
    [InlineData(PromptDelegation.ChoicesOnly, null)]
    public async Task Delegate_WithoutAChoiceThatIsAllowed_IsRefused(PromptDelegation delegation, string? name)
    {
        Func<string, bool, string?, CancellationToken, Task<string>>? run = null;
        CaptureDelegate(given => run = given);
        Plain();
        PromptSession session = Session(Record());
        session.Configuration.Delegation = delegation;
        session.Configuration.Helpers = [new() { Name = "reviewer", Description = "Checks", Setup = new CodexSetup() }];
        await session.Messages("start");

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => run!("task", false, name, CancellationToken.None));

        Assert.Contains("reviewer", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PromptDelegation.Off, true)]
    [InlineData(PromptDelegation.ChoicesOnly, false)]
    public async Task Delegation_WithNothingToHandTo_OffersNoDelegateTool(PromptDelegation delegation, bool listed)
    {
        Plain();
        PromptSession session = Session(Record());
        session.Configuration.Delegation = delegation;
        session.Configuration.Helpers = listed ? [new() { Name = "reviewer", Description = "Checks", Setup = new CodexSetup() }] : [];

        await session.Messages("start");

        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.All(tool => tool.Name != "delegate" && tool.Name != "task_wait")), It.IsAny<IPromptToolCalls?>()), Times.Once);
    }

    [Fact]
    public async Task Helpers_Changed_MakeTheDelegateToolAgainFromTheNextPrompt()
    {
        Plain();
        PromptSession session = Session(Record());
        PromptHelper reviewer = new() { Name = "reviewer", Description = "Checks", Setup = new CodexSetup() };
        await session.Messages("start");
        session.Configuration.Helpers = [reviewer];
        await session.Messages("again");
        session.Configuration.Helpers = [reviewer with { Effort = PromptEffort.Low }];
        await session.Messages("once more");

        libraryTools.Verify(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>()), Times.Exactly(2));
    }

    private void CaptureDelegate(Action<Func<string, bool, string?, CancellationToken, Task<string>>> capture)
        => libraryTools.Setup(mock => mock.CreateDelegate(It.IsAny<Func<string, bool, string?, CancellationToken, Task<string>>>(), It.IsAny<IPromptTasks>(), It.IsAny<IReadOnlyList<PromptHelper>>(), It.IsAny<bool>())).Callback<Func<string, bool, string?, CancellationToken, Task<string>>, IPromptTasks, IReadOnlyList<PromptHelper>, bool>((given, _, _, _) => capture(given)).Returns(() => Tool("delegate"));

    [Fact]
    public async Task EnableShell_TurnedOffAgain_ReplacesTheServerWithoutTheShell()
    {
        PromptSession session = Session(Record());
        Mock<IPromptToolServer> first = Server("http://127.0.0.1:1/mcp");
        toolHost.SetupSequence(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(first.Object).Returns(Server("http://127.0.0.1:2/mcp").Object);
        Plain();
        session.Configuration.IsShellAllowed = true;
        session.Transient.Tools.Add(Tool("mine"));
        await session.Messages("one");

        session.Configuration.IsShellAllowed = false;
        await session.Messages("two");

        first.Verify(mock => mock.DisposeAsync(), Times.Once);
        toolHost.Verify(mock => mock.Start(It.Is<IReadOnlyList<PromptTool>>(started => started.Select(tool => tool.Name).Where(name => !everyday.Contains(name)).SequenceEqual(new[] { "mine", "respond" })), It.IsAny<IPromptToolCalls?>()), Times.Once);
    }

    [Fact]
    public async Task EnableShell_WhenPersistentAndChanged_StartsANewProcess()
    {
        PromptSession session = Persistent();
        toolHost.SetupSequence(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server("http://127.0.0.1:1/mcp").Object).Returns(Server("http://127.0.0.1:2/mcp").Object);
        session.Configuration.IsShellAllowed = true;
        await session.Messages("one");

        session.Configuration.IsShellAllowed = false;
        session.Transient.Tools.Add(Tool("mine"));
        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(2));
    }

    [Fact]
    public void Tools_RejectTheNameOfTheShellTool()
    {
        PromptSession session = Session(Record());

        Assert.Throws<ArgumentException>(() => session.Transient.Tools.Add(Tool("shell")));
    }

    [Fact]
    public async Task Send_WithMounts_SaysTheAiHasFiles()
    {
        PromptSession session = LibrarySession();
        Library(Tool("read_file"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();

        await session.Messages("one");

        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.ApiKey == null && start.Schema == null && start.HasEndpoint() && start.HasFiles())), Times.Once);
    }

    [Fact]
    public async Task Send_WithLibraryTools_OffersThemWithTheCallersToolsAndBuildsThemOnce()
    {
        PromptSession session = LibrarySession();
        Library(Tool("read_file"), Tool("write_file"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        Plain();
        SetTools(session, Tool("mine"));

        await session.Messages("one");
        await session.Messages("two");

        Served("read_file", "write_file", "mine");
        libraryTools.Verify(mock => mock.Create(It.IsAny<IStore>()), Times.Once);
    }

    [Fact]
    public async Task Send_WithLibraryToolsThatAreNotAnyAndNoCallerTools_ServesOnlyTheRespondTool()
    {
        PromptSession session = LibrarySession();
        Library();
        Plain();

        await session.Messages("one");

        Served();
    }

    [Fact]
    public void Tools_RejectTheNameOfALibraryFileTool()
    {
        PromptSession session = LibrarySession();

        ArgumentException exception = Assert.Throws<ArgumentException>(() => SetTools(session, Tool("read_file")));

        Assert.Contains("library tool", exception.Message);
        SetTools(session, Tool("read_files"));
    }

    [Fact]
    public async Task Ask_JoinsEveryReply()
    {
        PromptSession session = Session(Record());
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), "hi", It.IsAny<CancellationToken>()))
            .Returns(Events(Event(PromptEngineEventKind.Reply, "one"), Event(PromptEngineEventKind.Reply, "two")));

        Assert.Equal("one\n\ntwo", await session.Request("hi"));
    }

    private async IAsyncEnumerable<PromptEngineEvent> UntilCancelled([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        await Task.Delay(Timeout.Infinite, cancellation);
        yield return Event(PromptEngineEventKind.Reply, "never");
    }

    private async IAsyncEnumerable<PromptEngineEvent> Blocked(Task release, Action started)
    {
        started();
        await release;
        yield return Event(PromptEngineEventKind.Reply, "done");
    }

    [Fact]
    public void Provider_IsTheOneOfTheEngine()
    {
        engine.SetupGet(mock => mock.Provider).Returns(PromptProvider.Local);

        Assert.Equal(PromptProvider.Local, Session(Record()).Provider);
    }

    [Fact]
    public async Task Settings_AfterDisposal_RefuseChanges()
    {
        PromptSession session = Session(Record());
        await session.DisposeAsync();

        PromptAssert.Refuses(PromptFailureKind.Disposed, () => session.Configuration.Effort = PromptEffort.High);
        PromptAssert.Refuses(PromptFailureKind.Disposed, () => session.Transient.Tools.Add(Tool("late")));
        Assert.Equal(PromptEffort.High, session.Configuration.Effort.Effort!.Value);
    }

    [Fact]
    public void Settings_ThatAreNotAllowedThrowAtOnceAndChangeNothing()
    {
        PromptSession session = Session(Record());

        Assert.Throws<ArgumentException>(() => session.Transient.Tools.Add(Tool("bad name")));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Configuration.Effort = (PromptEffort)99);

        Assert.Equal(PromptEffort.High, session.Configuration.Effort.Effort!.Value);
        Assert.Empty(session.Transient.Tools);
    }

    [Fact]
    public async Task ASettingChangedWhileAPromptStarts_IsNotMixedIntoThePromptAndIsStored()
    {
        PromptSession session = Session(Record());
        ConcurrentQueue<PromptSessionLink> saved = new();
        store.Setup(mock => mock.Find(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(Record().ToLink());
        store.Setup(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>())).Callback((PromptSessionLink link, CancellationToken _) => saved.Enqueue(link)).Returns(Task.CompletedTask);
        session.Transient.Tools.Add(Tool("alpha"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(() =>
        {
            session.Configuration.Instructions = "second";
            return Server().Object;
        });
        Plain();
        session.Configuration.Instructions = "first";
        await session.Messages("one");
        await session.DisposeAsync();

        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.Instructions!.Contains("first"))), Times.Once);
        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.Instructions!.Contains("second"))), Times.Never);
        Assert.Equal("second", saved.Last().Instructions);
    }

    [Fact]
    public async Task SystemAccessAllowedWhileAPromptStarts_DoesNotReachTheFilesOfThatPrompt()
    {
        string folder = Directory.CreateTempSubdirectory("liveai-test-").FullName;
        string outside = Path.Combine(folder, "outside.txt");
        await File.WriteAllTextAsync(outside, "secret");
        PromptSession session = Session(Record());
        IStore? files = null;
        libraryTools.Setup(mock => mock.Create(It.IsAny<IStore>())).Callback<IStore>(given => files = given).Returns([]);
        provider.Setup(mock => mock.Select(It.IsAny<PromptModelRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback(() => session.Configuration.IsSystemAccessAllowed = true)
            .ReturnsAsync(new PromptModelSelection { Model = TestModels.Model, Settings = new Dictionary<string, string>() });
        Plain();

        try
        {
            await session.Messages("one");

            await Assert.ThrowsAnyAsync<Exception>(() => files!.ReadText(outside));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task SeveralChangesBeforeAPrompt_CostOneRestartOfAKeptProcess()
    {
        PromptSession session = Persistent();
        await session.Messages("one");

        session.Configuration.Effort = PromptEffort.High;
        session.Configuration.Model = PromptCapability.Strong;
        session.Configuration.Instructions = "Be brief.";
        await session.Messages("two");

        runner.Verify(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>()), Times.Exactly(2));
        engine.Verify(mock => mock.CreatePersistentStart(It.Is<PromptEngineStart>(start => start.Model == "opus" && start.Settings["effort"] == "high" && start.Instructions.EndsWith("Be brief.") && start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Once);
    }

    [Fact]
    public async Task Send_RunsWithChangedSettingsAndStoresTheModelAndItsSettings()
    {
        PromptSession session = Session(Record());
        runner.Setup(mock => mock.Run(It.IsAny<IPromptEngine>(), It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Events());
        session.Configuration.Model = PromptCapability.Strong;
        session.Configuration.Effort = PromptEffort.Low;

        await session.Messages("one");
        await session.Messages("two");

        engine.Verify(mock => mock.CreateStart(It.Is<PromptEngineStart>(start => start.Model == "opus" && start.Settings["effort"] == "low" && start.ApiKey == null && start.Schema == null && start.OffersOnlyRespond())), Times.Exactly(2));
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => link.Capability == PromptCapability.Strong && link.Effort == PromptEffort.Low), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public void ANewSession_StartsWithTheDefaultSettings()
    {
        PromptSession session = Session(Record());
        IPromptSessionConfiguration configuration = session.Configuration;

        Assert.Equal((PromptCapability.Balanced, PromptEffort.High, false), (configuration.Model.Capability, configuration.Effort.Effort!.Value, configuration.IsShellAllowed));
        Assert.Empty(session.Transient.Tools);
        Assert.Empty(session.Transient.McpServers);
        Assert.Null(session.Transient.Asker);
        Assert.Null(configuration.Instructions);
    }

    [Fact]
    public async Task TheConfigurationIsStoredWhenAPromptStartsButNeitherToolsNorServersAre()
    {
        PromptSession graceful = Session(Record());
        PromptSession immediate = Session(Record());
        Plain();
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        graceful.Configuration.IsShellAllowed = true;
        graceful.Configuration.Instructions = "Be brief.";
        graceful.Transient.McpServers["db"] = PromptMcpServer.Http("https://example.com");
        graceful.Transient.Tools.Add(Tool("mine"));
        immediate.Configuration.IsShellAllowed = true;

        await graceful.Messages("one");
        immediate.Dispose();
        await immediate.DisposeAsync();
        await graceful.DisposeAsync();

        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => link.Id.ToString("N") == graceful.Id && link.IsShellAllowed && link.Instructions == "Be brief." && link.Unfinished != null), It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => link.Id.ToString("N") == immediate.Id), It.IsAny<CancellationToken>()), Times.Never);
    }

    private List<PromptInput> Turns()
    {
        List<PromptInput> turns = [];
        engine.Setup(mock => mock.Plain(It.IsAny<PromptInput>())).Returns((PromptInput turn) =>
        {
            turns.Add(turn);
            return turn.Text;
        });
        return turns;
    }

    private void Answers(string? aiSessionId = null)
        => runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() => Events([.. aiSessionId is null ? Array.Empty<PromptEngineEvent>() : [Event(PromptEngineEventKind.Session, aiSessionId)], Event(PromptEngineEventKind.Reply, "ok"), Event(PromptEngineEventKind.Finished)]));

    [Fact]
    public async Task Instructions_OnTheFirstPromptOfANewSession_AreNotToldAsANoteSinceTheyStartTheConversation()
    {
        engine.SetupGet(mock => mock.KeepsInstructions).Returns(true);
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record());
        Answers();
        session.Configuration.Instructions = "Be brief.";

        await session.Request("go");

        Assert.Empty(turns.Single().Notes);
    }

    [Fact]
    public async Task Instructions_OnTheFirstPromptOfALoadedSession_AreToldAsANoteToAToolThatKeepsTheOnesItBeganWith()
    {
        engine.SetupGet(mock => mock.KeepsInstructions).Returns(true);
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record("abc"));
        Answers();
        session.Configuration.Instructions = "Be brief.";

        await session.Request("go");
        await session.Request("again");

        Assert.Contains("Be brief.", Assert.Single(turns[0].Notes));
        Assert.Empty(turns[1].Notes);
    }

    [Fact]
    public async Task Instructions_OfAToolThatTakesThemWithEveryLaunch_AreNeverToldAsANote()
    {
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record("abc"));
        Answers();
        session.Configuration.Instructions = "Be brief.";

        await session.Request("go");
        session.Configuration.Instructions = "Be long.";
        await session.Request("again");

        Assert.All(turns, turn => Assert.Empty(turn.Notes));
    }

    [Fact]
    public async Task NoInstructions_OnTheFirstPromptOfALoadedSession_AreNotToldAtAll()
    {
        engine.SetupGet(mock => mock.KeepsInstructions).Returns(true);
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record("abc"));
        Answers();

        await session.Request("go");

        Assert.Empty(turns.Single().Notes);
    }

    [Fact]
    public async Task Instructions_ChangedBetweenPrompts_AreToldOnceWhateverTheyAreAndWhenTheyAreCleared()
    {
        engine.SetupGet(mock => mock.KeepsInstructions).Returns(true);
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record());
        Answers("abc");
        session.Configuration.Instructions = "Be brief.";
        await session.Request("one");

        session.Configuration.Instructions = "Answer in French.";
        await session.Request("two");
        await session.Request("three");
        session.Configuration.Instructions = null;
        await session.Request("four");

        Assert.Empty(turns[0].Notes);
        Assert.Contains("Answer in French.", Assert.Single(turns[1].Notes));
        Assert.Empty(turns[2].Notes);
        Assert.Contains("no longer apply", Assert.Single(turns[3].Notes));
    }

    [Fact]
    public async Task Instructions_OfAPromptThatFailedBeforeAnythingHappened_AreToldAgainWithTheNext()
    {
        engine.SetupGet(mock => mock.KeepsInstructions).Returns(true);
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record("abc"));
        runner.SetupSequence(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Events(Event(PromptEngineEventKind.Failed, "not now")))
            .Returns(Events(Event(PromptEngineEventKind.Reply, "ok"), Event(PromptEngineEventKind.Finished)));
        session.Configuration.Instructions = "Be brief.";

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => session.Request("go"));
        await session.Request("go");

        Assert.Equal("not now", exception.Message);
        Assert.All(turns, turn => Assert.Contains("Be brief.", Assert.Single(turn.Notes)));
        Assert.Equal(2, turns.Count);
    }

    [Fact]
    public async Task Fork_ContinuesTheConversationWithTheInstructionsItHoldsAndOnlyTellsWhatDiffers()
    {
        engine.SetupGet(mock => mock.KeepsInstructions).Returns(true);
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record("abc"));
        PromptSession branch = Session(Record("copy"));
        Answers();
        engine.Setup(mock => mock.Branch(It.Is<PromptEngineStart>(start => start.AiSessionId == "abc"), It.IsAny<PromptHistoryPoint?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptBranch { AiSessionId = "copy" });
        opener.Setup(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>())).Returns(branch);
        session.Configuration.Instructions = "Be brief.";
        await session.Request("go");

        IPromptSession fork = await session.Fork();
        await fork.Request("go");
        fork.Configuration.Instructions = "Answer in French.";
        await fork.Request("again");

        Assert.Equal(3, turns.Count);
        Assert.Contains("Be brief.", Assert.Single(turns[0].Notes));
        Assert.Empty(turns[1].Notes);
        Assert.Contains("Answer in French.", Assert.Single(turns[2].Notes));
    }

    [Fact]
    public async Task Send_WithANote_DeliversTheNoteWithThatInputOnly()
    {
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record());
        Answers();

        await session.Send("go", new PromptSendOptions { Notes = ["first"] });
        await Idle(session);
        await session.Send("again");
        await Idle(session);

        Assert.Equal(["first"], turns[0].Notes);
        Assert.Empty(turns[1].Notes);
    }

    [Fact]
    public async Task Send_WithSeveralNotes_DeliversThemInOrder()
    {
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record());
        Answers();

        await session.Send("go", new PromptSendOptions { Notes = ["one", "two", "three"] });
        await Idle(session);

        Assert.Equal(["one", "two", "three"], Assert.Single(turns).Notes);
    }

    [Fact]
    public async Task Send_ANoteThatWasNotDeliveredBecauseTheWorkFailed_StaysForTheNextInput()
    {
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record());
        runner.SetupSequence(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Events(Event(PromptEngineEventKind.Failed, "not now")))
            .Returns(Events(Event(PromptEngineEventKind.Reply, "ok"), Event(PromptEngineEventKind.Finished)));

        await session.Send("go", new PromptSendOptions { Notes = ["keep me"] });
        await Idle(session);
        await session.Send("go", new PromptSendOptions { Notes = ["and me"] });
        await Idle(session);

        Assert.Equal(["keep me"], turns[0].Notes);
        Assert.Equal(["keep me", "and me"], turns[1].Notes);
    }

    [Fact]
    public async Task Request_WithANote_DeliversTheNoteWithThatPromptOnly()
    {
        List<PromptInput> turns = Turns();
        PromptSession session = Session(Record());
        Answers();

        await session.Request("go", new PromptRequestOptions { Notes = ["the build passes"] });
        await session.Request("again");

        Assert.Equal(["the build passes"], turns[0].Notes);
        Assert.Empty(turns[1].Notes);
    }

    [Fact]
    public async Task Request_ABlankNote_Throws()
        => await Assert.ThrowsAsync<ArgumentException>(() => Session(Record()).Request("go", new PromptRequestOptions { Notes = [" "] }));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Send_ABlankNote_Throws(string note)
        => await Assert.ThrowsAsync<ArgumentException>(() => Session(Record()).Send("go", new PromptSendOptions { Notes = [note] }));

    [Fact]
    public async Task Send_AfterDisposal_Throws()
    {
        PromptSession session = Session(Record());
        await session.DisposeAsync();

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.Send("late", new PromptSendOptions { Notes = ["late"] }));
    }
}
