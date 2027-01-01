namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSessionModesTests
{
    private readonly Mock<IPromptSessionStore> store = new();

    private readonly Mock<IPromptEngine> engine = new();

    private readonly Mock<IPromptToolService> provider = new();

    private readonly Mock<ITurnRunner> runner = new();

    private readonly Mock<IPromptProcess> process = new();

    private readonly Mock<IPromptToolHost> toolHost = new();

    private readonly Mock<IPromptLibraryTools> libraryTools = new();

    private readonly Mock<IPromptSessionOpener> opener = new();

    public PromptSessionModesTests()
    {
        store.Setup(mock => mock.GetWorkspaceFolder(It.IsAny<Guid>())).Returns((Guid id) => TestWorkspaces.Of(id));
        store.SetupGet(mock => mock.Locks).Returns(new PromptSessionLocks(null));
        store.Setup(mock => mock.List(It.IsAny<CancellationToken>())).ReturnsAsync(new PromptStoredSessions([], true));
        engine.SetupGet(mock => mock.Identifier).Returns("Fake");
        provider.Setup(mock => mock.Select(It.IsAny<PromptModelRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptModelSelection { Model = TestModels.Model, Settings = new Dictionary<string, string> { ["effort"] = "medium" } });
        engine.Setup(mock => mock.Plain(It.IsAny<PromptInput>())).Returns((PromptInput input) => input.Text);
        engine.Setup(mock => mock.CreateStart(It.IsAny<PromptEngineStart>())).Returns(new ProcessStartInfo("tool"));
        libraryTools.SetupGet(mock => mock.Names).Returns(["read_file"]);
        libraryTools.SetupGet(mock => mock.ShellName).Returns("shell");
        libraryTools.OfferTheEverydayTools();
        libraryTools.Setup(mock => mock.Create(It.IsAny<IStore>())).Returns([]);
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(() => Server().Object);
    }

    private PromptSession Session(string? aiSessionId = null, ILogger? logger = null, TimeProvider? time = null)
        => new(new PromptSessionRecordBuilder { AiSessionId = aiSessionId }.Build(engine.Object), null, store.Object, provider.Object, engine.Object, runner.Object, toolHost.Object, libraryTools.Object, opener.Object, logger, time);

    private Mock<IPromptToolServer> Server()
    {
        Mock<IPromptToolServer> server = new();
        server.SetupGet(mock => mock.Endpoint).Returns(new ToolEndpoint { Url = "http://127.0.0.1:1/mcp", Token = "t", Names = [] });
        return server;
    }

    private PromptEngineEvent Event(PromptEngineEventKind kind, string text = "")
        => new() { Kind = kind, Text = text };

    private async IAsyncEnumerable<PromptEngineEvent> Replying(string text)
    {
        await Task.Yield();
        yield return Event(PromptEngineEventKind.Reply, text);
    }

    private async IAsyncEnumerable<PromptEngineEvent> Blocked(Task release, Action started, string text = "done")
    {
        started();
        await release;
        yield return Event(PromptEngineEventKind.Reply, text);
    }

    private void Conversing(Func<IAsyncEnumerable<PromptEngineEvent>> work)
    {
        engine.SetupGet(mock => mock.CanPersist).Returns(true);
        engine.Setup(mock => mock.CreatePersistentStart(It.IsAny<PromptEngineStart>())).Returns(new ProcessStartInfo("tool"));
        runner.Setup(mock => mock.Open(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<PromptEngineStart>())).Returns(process.Object);
        process.SetupGet(mock => mock.IsRunning).Returns(true);
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns(work);
    }

    private async IAsyncEnumerable<PromptEngineEvent> Working(Task release, Action started, IReadOnlyList<string>? read = null)
    {
        started();
        await release;

        foreach (string id in read ?? [])
        {
            yield return Event(PromptEngineEventKind.Read, id);
        }

        yield return Event(PromptEngineEventKind.Reply, "done");
        yield return Event(PromptEngineEventKind.Finished);
    }

    private async Task Eventually(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private void Answers(string prompt, Func<IAsyncEnumerable<PromptEngineEvent>> answer)
        => runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), prompt, It.IsAny<CancellationToken>())).Returns(answer);

    [Fact]
    public async Task ADirectRequest_PutsTheSessionInTheRespondingStateAndTheEventsReportTheStatesAndWhatTheAiSays()
    {
        PromptSession session = Session();
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        Answers("hi", () => Replying("hello"));
        Assert.Equal(PromptSessionState.Waiting, session.State);

        string reply = await session.Request("hi");
        await recorder.Until(values => values.Count(output => output is not PromptModelEvent) >= 3);
        PromptEvent[] events = [.. recorder.Values.Where(output => output is not PromptModelEvent)];

        Assert.Equal("hello", reply);
        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.Equal([PromptSessionState.Responding, PromptSessionState.Waiting], recorder.Values.OfType<PromptStateEvent>().Select(change => change.State));
        Assert.Equal(["hello"], recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text));
        Assert.IsType<PromptStateEvent>(events[0]);
        Assert.IsType<PromptMessageEvent>(events[1]);
        Assert.IsType<PromptStateEvent>(events[2]);
    }

    [Fact]
    public async Task Send_WhileWaiting_StartsWorkWhoseEventsAreReported()
    {
        PromptSession session = Session();
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        Answers("hello", () => Replying("working on it"));

        await session.Send("hello");
        await Eventually(() => session.State == PromptSessionState.Waiting && recorder.Values.Count >= 3);

        Assert.Equal([PromptSessionState.Working, PromptSessionState.Waiting], recorder.Values.OfType<PromptStateEvent>().Select(change => change.State));
        Assert.Equal(["working on it"], recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text));
    }

    [Fact]
    public async Task Send_WhileTheAiIsWorkingOnAnEngineThatCannotTakeInputMidWork_WaitsAndGoesToTheAiWhenTheWorkEnds()
    {
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Answers("one", () => Blocked(release.Task, () => Interlocked.Increment(ref started)));
        Answers("two\n\nthree", () => Replying("both"));

        await session.Send("one");
        await Eventually(() => Volatile.Read(ref started) == 1);
        await session.Send("two");
        await session.Send("three");
        Assert.Equal(PromptSessionState.Working, session.State);
        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting);

        runner.Verify(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "one", It.IsAny<CancellationToken>()), Times.Once);
        runner.Verify(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "two\n\nthree", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Send_WhileTheAiIsWorkingOnAnEngineThatTakesInputMidWork_GivesItToTheRunningProcessAtOnce()
    {
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        List<string> read = [];
        Conversing(() => Working(release.Task, () => Interlocked.Increment(ref started), read));
        process.Setup(mock => mock.Steer(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Callback<PromptInput, CancellationToken>((input, _) => read.Add(input.Id!)).ReturnsAsync(true);
        await session.Send("one");
        await Eventually(() => Volatile.Read(ref started) == 1);

        await session.Send("two");

        process.Verify(mock => mock.Steer(It.Is<PromptInput>(input => input.Text == "two"), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(PromptSessionState.Working, session.State);
        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting);
        process.Verify(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Send_WhenTheProcessCannotTakeTheInputAnymore_WaitsAndRunsAsWorkOfItsOwn()
    {
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Conversing(() => Working(release.Task, () => Interlocked.Increment(ref started)));
        process.Setup(mock => mock.Steer(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        await session.Send("one");
        await Eventually(() => Volatile.Read(ref started) == 1);

        await session.Send("two");
        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting && Volatile.Read(ref started) == 2);

        process.Verify(mock => mock.Run(It.Is<PromptInput>(input => input.Text == "one"), It.IsAny<CancellationToken>()), Times.Once);
        process.Verify(mock => mock.Run(It.Is<PromptInput>(input => input.Text == "two"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Send_WhenTheProcessTookInputThatItNeverRecorded_GivesItAgainAsTheNextWork(bool fails)
    {
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        List<PromptInput> runs = [];

        async IAsyncEnumerable<PromptEngineEvent> Ending()
        {
            Interlocked.Increment(ref started);
            await release.Task;
            yield return Event(fails && started == 1 ? PromptEngineEventKind.Failed : PromptEngineEventKind.Finished, "boom");
        }

        Conversing(Ending);
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Callback<PromptInput, CancellationToken>((input, _) => runs.Add(input)).Returns(Ending);
        process.Setup(mock => mock.Steer(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        await session.Send("one");
        await Eventually(() => Volatile.Read(ref started) == 1);
        await session.Send("two", new PromptSendOptions { Notes = ["keep"] });

        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting && Volatile.Read(ref started) == 2);

        Assert.Equal(["one", "two"], runs.Select(input => input.Text));
        Assert.Equal(["keep"], runs[1].Notes);
    }

    [Fact]
    public async Task Interrupt_CancelsTheToolCallsAfterTellingTheProcessAndTheEndOfTheWorkWaitsForThem()
    {
        List<string> order = [];
        Mock<IPromptToolServer> server = Server();
        server.Setup(mock => mock.Interrupt()).Callback(() => order.Add("calls"));
        server.Setup(mock => mock.Finish()).Callback(() => order.Add("finish")).Returns(Task.CompletedTask);
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(server.Object);
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Conversing(() => Working(release.Task, () => Interlocked.Increment(ref started)));
        process.Setup(mock => mock.Interrupt(It.IsAny<CancellationToken>())).Callback(() => order.Add("process")).ReturnsAsync(true);
        await session.Send("one");
        await Eventually(() => Volatile.Read(ref started) == 1);

        Assert.True(await session.Interrupt());
        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting);

        Assert.Equal(["process", "calls", "finish"], order);
    }

    private async IAsyncEnumerable<PromptEngineEvent> Hanging(Task stopped, Action started, [EnumeratorCancellation] CancellationToken cancellation)
    {
        started();
        await stopped.WaitAsync(cancellation);
        yield return Event(PromptEngineEventKind.Failed, "the process ended");
    }

    private (TaskCompletionSource Stopped, Func<bool> IsStarted, Func<bool> IsCancelled) Stubborn(bool endsWhenStopped, bool isAsked = true)
    {
        TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool started = false;
        CancellationToken token = default;
        Conversing(() => Replying("unused"));
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns((PromptInput _, CancellationToken cancellation) => Hanging(stopped.Task, () => (started, token) = (true, cancellation), cancellation));
        process.Setup(mock => mock.Compact(It.IsAny<CancellationToken>())).Returns((CancellationToken cancellation) => Hanging(stopped.Task, () => (started, token) = (true, cancellation), cancellation));
        process.Setup(mock => mock.Interrupt(It.IsAny<CancellationToken>())).ReturnsAsync(isAsked);

        if (endsWhenStopped)
        {
            process.Setup(mock => mock.Stop()).Callback(() => stopped.TrySetResult());
        }

        return (stopped, () => Volatile.Read(ref started), () => token.IsCancellationRequested);
    }

    // A request throws when it is interrupted, and a compaction just ends.
    private Task Stopped(Task work, bool isCompaction = false)
        => isCompaction ? work.WaitAsync(TimeSpan.FromSeconds(10)) : PromptAssert.Fails(PromptFailureKind.Interrupted, () => work.WaitAsync(TimeSpan.FromSeconds(10)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Interrupt_WhenTheToolDoesNotStop_EndsItsProcessAfterTheDeadline(bool compacting)
    {
        ManualTime time = new();
        (_, Func<bool> isStarted, Func<bool> isCancelled) = Stubborn(true);
        PromptSession session = Session(time: time);
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        Task work = compacting ? session.Compact() : session.Request("one");
        await Eventually(isStarted);

        Assert.True(await session.Interrupt());
        time.Advance(TimeSpan.FromSeconds(9.9));
        process.Verify(mock => mock.Stop(), Times.Never);
        time.Advance(TimeSpan.FromSeconds(0.1));

        await Stopped(work, compacting);
        await recorder.Until(values => values.Any(output => output is PromptInterruptedEvent));
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
        Assert.False(isCancelled());
        process.Verify(mock => mock.Stop(), Times.AtLeastOnce);
        process.Verify(mock => mock.DisposeAsync(), Times.Once);
        Assert.Equal(PromptSessionState.Waiting, session.State);
    }

    [Fact]
    public async Task Interrupt_WhenEndingTheProcessDoesNotEndTheWork_CancelsIt()
    {
        ManualTime time = new();
        (_, Func<bool> isStarted, Func<bool> isCancelled) = Stubborn(false);
        PromptSession session = Session(time: time);
        Task<string> work = session.Request("one");
        await Eventually(isStarted);

        Assert.True(await session.Interrupt());
        int timers = time.CreatedTimers;
        time.Advance(TimeSpan.FromSeconds(10));
        await Eventually(() => time.CreatedTimers > timers);
        Assert.False(isCancelled());
        time.Advance(TimeSpan.FromSeconds(2));

        await Stopped(work);
        Assert.True(isCancelled());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Interrupt_WhenTheToolCannotBeAskedYet_CancelsTheWorkAtOnce(bool compacting)
    {
        (_, Func<bool> isStarted, Func<bool> isCancelled) = Stubborn(false, false);
        PromptSession session = Session(time: new ManualTime());
        Task work = compacting ? session.Compact() : session.Request("one");
        await Eventually(isStarted);

        Assert.True(await session.Interrupt());

        await Stopped(work, compacting);
        Assert.True(isCancelled());
    }

    [Fact]
    public async Task Interrupt_WhenTheToolStopsInTime_KeepsItsProcess()
    {
        ManualTime time = new();
        (TaskCompletionSource stopped, Func<bool> isStarted, _) = Stubborn(true);
        process.Setup(mock => mock.Interrupt(It.IsAny<CancellationToken>())).Callback(() => stopped.TrySetResult()).ReturnsAsync(true);
        PromptSession session = Session(time: time);
        Task<string> work = session.Request("one");
        await Eventually(isStarted);

        Assert.True(await session.Interrupt());
        await Stopped(work);
        time.Advance(TimeSpan.FromSeconds(30));

        process.Verify(mock => mock.Stop(), Times.Never);
        process.Verify(mock => mock.DisposeAsync(), Times.Never);
    }

    [Theory]
    [InlineData("interrupt", PromptRequestMode.Direct, PromptFailureKind.Interrupted, false)]
    [InlineData("interrupt", PromptRequestMode.Direct, PromptFailureKind.Interrupted, true)]
    [InlineData("interrupt", PromptRequestMode.Mixed, PromptFailureKind.Interrupted, false)]
    [InlineData("interrupt", PromptRequestMode.Mixed, PromptFailureKind.Interrupted, true)]
    [InlineData("close", PromptRequestMode.Direct, PromptFailureKind.Disposed, false)]
    [InlineData("close", PromptRequestMode.Direct, PromptFailureKind.Disposed, true)]
    [InlineData("close", PromptRequestMode.Mixed, PromptFailureKind.Disposed, false)]
    [InlineData("close", PromptRequestMode.Mixed, PromptFailureKind.Disposed, true)]
    [InlineData("fail", PromptRequestMode.Direct, PromptFailureKind.Overloaded, false)]
    [InlineData("fail", PromptRequestMode.Direct, PromptFailureKind.Overloaded, true)]
    [InlineData("fail", PromptRequestMode.Mixed, PromptFailureKind.Overloaded, false)]
    [InlineData("fail", PromptRequestMode.Mixed, PromptFailureKind.Overloaded, true)]
    public async Task ARequestThatIsEnded_SaysHowAndHasWhatWasWritten(string ending, PromptRequestMode mode, PromptFailureKind kind, bool isStreamed)
    {
        PromptSession session = Session();
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        TaskCompletionSource failing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((IPromptEngine _, ProcessStartInfo _, string _, CancellationToken cancellation) => Partly(isStreamed, failing.Task, cancellation));
        Task<string> request = session.Request("go", new PromptRequestOptions { Mode = mode });
        await recorder.Until(values => values.Any(happened => happened is PromptMessageEvent or PromptDeltaEvent { Text: "tial" }));

        switch (ending)
        {
            case "interrupt":
                await session.Interrupt();
                break;
            case "close":
                session.Dispose();
                break;
            default:
                failing.SetResult();
                break;
        }

        Assert.Equal("partial", (await PromptAssert.Fails(kind, () => request.WaitAsync(TimeSpan.FromSeconds(10)))).Output);
        await session.DisposeAsync();
        await recorder.Until(_ => recorder.IsCompleted);
        Assert.Equal(ending == "fail" ? 1 : 0, recorder.Values.OfType<PromptFailureEvent>().Count());
    }

    private async IAsyncEnumerable<PromptEngineEvent> Partly(bool isStreamed, Task failing, [EnumeratorCancellation] CancellationToken cancellation)
    {
        if (isStreamed)
        {
            yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Event, Event = new PromptDeltaEvent { Text = "par" } };
            yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Event, Event = new PromptDeltaEvent { Text = "tial" } };
        }
        else
        {
            yield return Event(PromptEngineEventKind.Reply, "partial");
        }

        await failing.WaitAsync(cancellation);
        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Failed, Failure = new PromptFailure { Kind = PromptFailureKind.Overloaded, Message = "busy" } };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatWasStreamedBeforeTheToolBeganTheMessageAgain_IsNotPartOfWhatWasWritten(bool isFallback)
    {
        PromptSession session = Session();
        PromptFailure failure = new() { Kind = PromptFailureKind.Connection, Message = "lost" };
        PromptEvent again = isFallback ? new PromptModelChangedEvent { To = "other", Reason = "refusal" } : new PromptRetryEvent { Attempt = 1, Failure = failure };
        Answers("go", () => Streaming(Piece("half"), new PromptEngineEvent { Kind = PromptEngineEventKind.Event, Event = again }, Piece("who"), Piece("le"), PromptEngineEvent.Failed(failure)));
        Answers("stay", () => Streaming(Piece("half"), new PromptEngineEvent { Kind = PromptEngineEventKind.Event, Event = again }, PromptEngineEvent.Failed(failure)));

        Assert.Equal("whole", (await PromptAssert.Fails(PromptFailureKind.Connection, () => session.Request("go"))).Output);
        Assert.Equal("half", (await PromptAssert.Fails(PromptFailureKind.Connection, () => session.Request("stay"))).Output);
    }

    [Fact]
    public async Task OnlyBlanksThatWereStreamed_AreNoMessage()
    {
        PromptSession session = Session();
        Answers("go", () => Streaming(Piece("\n\n"), PromptEngineEvent.Failed(new PromptFailure { Kind = PromptFailureKind.Overloaded, Message = "busy" })));

        PromptResult result = await session.Start("go").Result;

        Assert.Equal((PromptEnd.Failed, string.Empty, null), (result.End, result.Text, result.LastMessage));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStructuredAnswerThatIsHeldBack_IsReportedWhenTheProcessBreaks(bool isStreaming)
    {
        PromptSession session = Session();
        engine.Setup(mock => mock.FormatSchema(It.IsAny<JsonElement>())).Returns((JsonElement schema) => schema.GetRawText());
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => Breaking(isStreaming ? [Event(PromptEngineEventKind.Reply, "first"), Piece("second")] : [Event(PromptEngineEventKind.Reply, "first")]));
        IPromptWork work = session.Start("go", new PromptRequestOptions { Schema = JsonElement.Parse("""{"type":"object"}""") });

        PromptResult result = await work.Result;

        Assert.Equal(isStreaming ? ["first", "second"] : ["first"], (await work.Events().ToListAsync()).OfType<PromptMessageEvent>().Select(message => message.Text));
        Assert.Equal((PromptEnd.Failed, isStreaming ? "second" : "first"), (result.End, result.Text));
    }

    private PromptEngineEvent Piece(string text)
        => new() { Kind = PromptEngineEventKind.Event, Event = new PromptDeltaEvent { Text = text } };

    private async IAsyncEnumerable<PromptEngineEvent> Streaming(params PromptEngineEvent[] events)
    {
        foreach (PromptEngineEvent happened in events)
        {
            await Task.Yield();
            yield return happened;
        }
    }

    private async IAsyncEnumerable<PromptEngineEvent> Breaking(IReadOnlyList<PromptEngineEvent> events)
    {
        await foreach (PromptEngineEvent happened in Streaming([.. events]))
        {
            yield return happened;
        }

        throw new IOException("broken pipe");
    }

    [Fact]
    public async Task AnAnswer_IsGivenAlsoWhenItsTemporarySessionCannotBeDeleted()
    {
        PromptSession session = Session("origin");
        engine.Setup(mock => mock.Branch(It.IsAny<PromptEngineStart>(), It.IsAny<PromptHistoryPoint?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptBranch { ForkedFrom = "origin" });
        opener.Setup(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>())).Returns(Session());
        provider.Setup(mock => mock.Delete(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new UnauthorizedAccessException("no"));
        Answers("quick", () => Replying("answer"));

        Assert.Equal("answer", await session.Request("quick", new PromptRequestOptions { Mode = PromptRequestMode.Fork }));
    }

    [Fact]
    public async Task Send_WhenTheProcessFailsToTakeTheInput_ThrowsAndDoesNotRunItLater()
    {
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Conversing(() => Working(release.Task, () => Interlocked.Increment(ref started)));
        process.Setup(mock => mock.Steer(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("broken pipe"));
        await session.Send("one");
        await Eventually(() => Volatile.Read(ref started) == 1);

        await PromptAssert.Fails(PromptFailureKind.Unknown, () => session.Send("two", new PromptSendOptions { Notes = ["keep"] }));
        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting);
        await session.Send("three");
        await Eventually(() => Volatile.Read(ref started) == 2);

        process.Verify(mock => mock.Run(It.Is<PromptInput>(input => input.Text == "two"), It.IsAny<CancellationToken>()), Times.Never);
        process.Verify(mock => mock.Run(It.Is<PromptInput>(input => input.Text == "three" && input.Notes.SequenceEqual(new[] { "keep" })), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Send_WithANoteWhileTheAiIsWorking_DoesNotRepeatTheNotesThePromptStartedWith()
    {
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        List<PromptInput> runs = [];
        List<PromptInput> steers = [];
        Conversing(() => Working(release.Task, () => Interlocked.Increment(ref started)));
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns((PromptInput input, CancellationToken _) =>
        {
            runs.Add(input);
            return Working(release.Task, () => Interlocked.Increment(ref started));
        });
        process.Setup(mock => mock.Steer(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Callback<PromptInput, CancellationToken>((input, _) => steers.Add(input)).ReturnsAsync(true);
        await session.Send("one", new PromptSendOptions { Notes = ["a"] });
        await Eventually(() => Volatile.Read(ref started) == 1);

        await session.Send("two", new PromptSendOptions { Notes = ["b"] });

        Assert.Equal(["a"], Assert.Single(runs).Notes);
        Assert.Equal(["b"], Assert.Single(steers).Notes);
        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting);
    }

    [Fact]
    public async Task Send_WithANoteBeforeTheWorkHasItsModel_TellsTheNoteOnce()
    {
        PromptSession session = Session();
        TaskCompletionSource selecting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource selected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<PromptInput> runs = new();
        Conversing(() => Replying("done"));
        process.Setup(mock => mock.Run(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns((PromptInput input, CancellationToken _) =>
        {
            runs.Enqueue(input);
            return Replying("done");
        });
        provider.Setup(mock => mock.Select(It.IsAny<PromptModelRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(async () =>
        {
            selecting.TrySetResult();
            await selected.Task;
            return new PromptModelSelection { Model = TestModels.Model, Settings = new Dictionary<string, string>() };
        });
        await session.Send("one", new PromptSendOptions { Notes = ["a"] });
        await selecting.Task;

        await session.Send("two", new PromptSendOptions { Notes = ["b"] });
        selected.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting);

        Assert.True(runs.TryPeek(out PromptInput? run));
        Assert.Equal("one\n\ntwo", run.Text);
        Assert.Equal(["a", "b"], run.Notes);
    }

    [Fact]
    public async Task ARequestThatWaitsWhileTheSessionMoves_GivesItsFilesTheWayTheNewProviderTakesThem()
    {
        Mock<IPromptEngine> next = new();
        next.SetupGet(mock => mock.Identifier).Returns("Next");
        next.SetupGet(mock => mock.Provider).Returns(PromptProvider.Codex);
        next.Setup(mock => mock.Accepts("application/pdf")).Returns(false);
        engine.Setup(mock => mock.Accepts("application/pdf")).Returns(true);
        engine.Setup(mock => mock.Materialize(It.IsAny<PromptEngineStart>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptBranch());
        Mock<IPromptToolService> owner = new();
        owner.SetupGet(mock => mock.Engine).Returns(next.Object);
        PromptSetup setup = new CodexSetup();
        provider.Setup(mock => mock.Route(setup, null)).Returns(new PromptHelperRoute(owner.Object, setup, null));
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Setup(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>())).Returns(() =>
        {
            saving.TrySetResult();
            return saved.Task;
        });
        PromptSession session = Session();
        Task switching = session.Switch(setup);
        await saving.Task;

        Task<string> asking = session.Request("read it", new PromptRequestOptions { Attachments = [new PromptAttachment { Name = "a.pdf", MediaType = "application/pdf", Content = new byte[] { 1 } }] });
        saved.SetResult();
        await switching;

        PromptException refused = await PromptAssert.Fails(PromptFailureKind.Unsupported, () => asking);
        Assert.Contains("Next cannot be given", refused.Message, StringComparison.Ordinal);
        Assert.Equal(PromptSessionState.Waiting, session.State);
    }

    [Fact]
    public async Task ASessionClosedWhileItMoves_IsNotStoredWithAModelOfTheProviderItLeft()
    {
        Mock<IPromptEngine> next = new();
        next.SetupGet(mock => mock.Identifier).Returns("Next");
        next.SetupGet(mock => mock.Provider).Returns(PromptProvider.Codex);
        engine.Setup(mock => mock.Materialize(It.IsAny<PromptEngineStart>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptBranch());
        Mock<IPromptToolService> owner = new();
        owner.SetupGet(mock => mock.Engine).Returns(next.Object);
        PromptSetup setup = new CodexSetup();
        provider.Setup(mock => mock.Route(setup, null)).Returns(new PromptHelperRoute(owner.Object, setup, null));
        PromptSession session = Session();
        session.Configuration.Model = PromptModelTarget.Named("opus");
        session.Configuration.Effort = PromptEffortTarget.Named("xhigh");
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<PromptSessionLink> links = new();
        store.Setup(mock => mock.Find(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => links.LastOrDefault());
        store.Setup(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>())).Returns(async (PromptSessionLink link, CancellationToken _) =>
        {
            saving.TrySetResult();
            await saved.Task;
            links.Enqueue(link);
        });
        Task switching = session.Switch(setup);
        await saving.Task;

        Task closing = session.DisposeAsync().AsTask();
        saved.SetResult();
        await switching;
        await closing;

        Assert.All(links, link => Assert.Equal((PromptProvider.Codex, null, null), (link.Provider, link.Model, link.EffortLevel)));
        Assert.Equal(PromptCapability.Strong, links.Last().Capability);
    }

    [Fact]
    public async Task ASessionWithALogger_ReportsItsStatesAndTheFailuresOfItsWork()
    {
        ListLogger logger = new();
        PromptSession session = Session(logger: logger);
        Answers("hi", () => Replying("hello"));
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "bad", It.IsAny<CancellationToken>())).Returns(() => FailedTurn());

        await session.Request("hi");
        await session.Send("bad");
        await Eventually(() => logger.Entries.Any(entry => entry.Level == LogLevel.Warning));

        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message.EndsWith("is now Responding."));
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message.EndsWith("is now Waiting."));
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message.Contains("is now Working"));
        (LogLevel level, string message, Exception? exception) = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(session.Id, message);
        Assert.IsType<PromptException>(exception);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("hello") || entry.Message.Contains("\"hi\""));
    }

    [Fact]
    public async Task ADirectRequest_WhileTheAiIsWorkingOnInput_ThrowsAStateException()
    {
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Answers("work", () => Blocked(release.Task, () => Interlocked.Increment(ref started)));
        await session.Send("work");
        await Eventually(() => Volatile.Read(ref started) == 1);

        await PromptAssert.Fails(PromptFailureKind.WrongState, () => session.Request("ask"), "session_busy");

        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting);
    }

    [Fact]
    public async Task WorkThatFails_IsReportedAsAFailureEventAndTheSessionGoesOnWaiting()
    {
        PromptSession session = Session();
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "bad", It.IsAny<CancellationToken>())).Returns(() => FailedTurn());
        Answers("good", () => Replying("fine"));

        await session.Send("bad");
        await Eventually(() => session.State == PromptSessionState.Waiting);
        await session.Send("good");
        await Eventually(() => recorder.Values.OfType<PromptMessageEvent>().Any());

        Assert.Equal("broke", Assert.Single(recorder.Values.OfType<PromptFailureEvent>()).Message);
        Assert.Equal(["fine"], recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text));
    }

    [Fact]
    public async Task ADirectRequestThatFails_ThrowsAndReportsAFailureEvent()
    {
        PromptSession session = Session();
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), "bad", It.IsAny<CancellationToken>())).Returns(() => FailedTurn());

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => session.Request("bad"));
        await recorder.Until(values => values.OfType<PromptFailureEvent>().Any());

        Assert.Equal("broke", exception.Message);
        Assert.Equal("broke", Assert.Single(recorder.Values.OfType<PromptFailureEvent>()).Message);
        Assert.Equal(PromptSessionState.Waiting, session.State);
    }

    [Fact]
    public async Task TheEvents_CompleteWhenTheSessionIsDisposed()
    {
        PromptSession session = Session();
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await session.DisposeAsync();
        await recorder.Ended();

        Assert.True(recorder.IsCompleted);
    }

    [Fact]
    public async Task TheEvents_AreNotReplayedToAWatcherThatArrivesLate()
    {
        PromptSession session = Session();
        Answers("hi", () => Replying("hello"));
        await session.Request("hi");
        Recorder<PromptEvent> late = new();

        late.Watch(session);

        Assert.Empty(late.Values);
    }

    [Fact]
    public async Task AForkRequest_IsAskedInACopyThatIsThrownAwayAndTheMainSessionIsNotTouched()
    {
        PromptSession session = Session("origin");
        PromptSession fork = Session();
        engine.Setup(mock => mock.Branch(It.IsAny<PromptEngineStart>(), It.IsAny<PromptHistoryPoint?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptBranch { ForkedFrom = "origin" });
        opener.Setup(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>())).Returns(fork);
        Answers("side question", () => Replying("side answer"));
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        string reply = await session.Request("side question", new PromptRequestOptions { Mode = PromptRequestMode.Fork });

        Assert.Equal("side answer", reply);
        Assert.Empty(recorder.Values);
        Assert.Equal(PromptSessionState.Waiting, session.State);
        provider.Verify(mock => mock.Delete(fork.Id, It.IsAny<CancellationToken>()), Times.Once);
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => fork.Send("late"));
    }

    [Fact]
    public async Task AForkRequest_WorksWithTheSessionStorageOfTheSession()
    {
        libraryTools.SetupGet(mock => mock.SessionName).Returns(".liveai-session");
        libraryTools.SetupGet(mock => mock.TempName).Returns(".liveai-temp");
        PromptSession session = Session("origin");
        PromptSession fork = Session();
        engine.Setup(mock => mock.Branch(It.IsAny<PromptEngineStart>(), It.IsAny<PromptHistoryPoint?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptBranch { ForkedFrom = "origin" });
        opener.Setup(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>())).Returns(fork);
        await session.Workspace.WriteText(".liveai-session/note.txt", "noted");
        string? seen = null;

        async IAsyncEnumerable<PromptEngineEvent> Reading()
        {
            seen = await fork.Workspace.ReadText(".liveai-session/note.txt");

            await foreach (PromptEngineEvent reported in Replying("answer"))
            {
                yield return reported;
            }
        }

        Answers("side question", Reading);

        await session.Request("side question", new PromptRequestOptions { Mode = PromptRequestMode.Fork });

        Assert.Equal("noted", seen);
        Assert.Equal("noted", await session.Workspace.ReadText(".liveai-session/note.txt"));
    }

    [Fact]
    public async Task AFork_ThatCannotBeMoved_LeavesTheTemporaryFolderItWasGivenAsItWas()
    {
        using TempFolder temp = new();
        string chosen = Directory.CreateDirectory(temp.Combine("chosen")).FullName;
        string moved = Directory.CreateDirectory(temp.Combine("moved")).FullName;
        PromptSession session = Session("origin");
        PromptSession fork = new(new PromptSessionRecordBuilder { AiSessionId = "copy" }.Build(engine.Object), null, store.Object, provider.Object, engine.Object, runner.Object, toolHost.Object, libraryTools.Object, opener.Object, folders: new PromptSessionFolders(chosen, null));
        string left = Path.Combine(chosen, "left.txt");
        File.WriteAllText(left, "x");
        engine.Setup(mock => mock.Branch(It.IsAny<PromptEngineStart>(), It.IsAny<PromptHistoryPoint?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptBranch { AiSessionId = "copy" });
        engine.Setup(mock => mock.HasSession(It.IsAny<string>())).Returns(true);
        engine.Setup(mock => mock.MoveSession(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new PromptException("cannot move"));
        opener.Setup(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>())).Returns(fork);

        await Assert.ThrowsAsync<PromptException>(() => session.Fork(new PromptForkOptions { TempFolder = chosen, WorkspacePath = moved }));

        Assert.True(File.Exists(left));
    }

    [Fact]
    public async Task AForkRequest_CanBeAskedWhileTheMainSessionIsWorkingAndWhileItIsResponding()
    {
        PromptSession session = Session("origin");
        engine.Setup(mock => mock.Branch(It.IsAny<PromptEngineStart>(), It.IsAny<PromptHistoryPoint?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptBranch { ForkedFrom = "origin" });
        opener.SetupSequence(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>())).Returns(Session()).Returns(Session());
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Answers("work", () => Blocked(release.Task, () => Interlocked.Increment(ref started)));
        Answers("quick", () => Replying("answer"));
        await session.Send("work");
        await Eventually(() => Volatile.Read(ref started) == 1);

        Assert.Equal("answer", await session.Request("quick", new PromptRequestOptions { Mode = PromptRequestMode.Fork }));
        Assert.Equal(PromptSessionState.Working, session.State);
        release.SetResult();
        await Eventually(() => session.State == PromptSessionState.Waiting);
    }

    [Fact]
    public async Task AMixedRequest_IsGivenToTheAiAsInputAndAnsweredThroughTheRespondToolWithItsUniqueIdentifier()
    {
        PromptSession session = Session();
        IReadOnlyList<PromptTool>? offered = null;
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Callback<IReadOnlyList<PromptTool>, IPromptToolCalls?>((tools, _) => offered = tools).Returns(Server().Object);
        string? seen = null;
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns((IPromptEngine _, ProcessStartInfo _, string text, CancellationToken token) =>
        {
            seen = text;
            return CallingRespond(offered!, text, token);
        });

        Answer answer = await session.Request<Answer>("rate it", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });

        Assert.Equal(new Answer("fine", 4), answer);
        Assert.Contains("rate it", seen);
        Assert.Matches("Request r[0-9a-f]{12}:", seen);
        Assert.Contains("respond", seen);
        Assert.Equal(["respond"], offered!.Select(tool => tool.Name).Where(name => name is not ("current_time" or "tool_search" or "delegate")));
        await Eventually(() => session.State == PromptSessionState.Waiting);
    }

    [Fact]
    public async Task AMixedRequest_ThatTheAiDoesNotAnswerInItsWork_Fails()
    {
        PromptSession session = Session();
        Answers("question", () => Replying("I will think about it"));
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Returns(Server().Object);
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.Is<string>(text => text.Contains("question")), It.IsAny<CancellationToken>())).Returns(() => Replying("I will think about it"));

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => session.Request("question", new PromptRequestOptions { Mode = PromptRequestMode.Mixed }));

        Assert.Contains("without answering", exception.Message);
    }

    [Fact]
    public async Task TheRespondTool_RefusesAnAnswerThatLacksAPropertyTheSchemaRequiresAndAnUnknownRequest()
    {
        PromptSession session = Session();
        IReadOnlyList<PromptTool>? offered = null;
        string? identifier = null;
        TaskCompletionSource<Exception> refused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        toolHost.Setup(mock => mock.Start(It.IsAny<IReadOnlyList<PromptTool>>(), It.IsAny<IPromptToolCalls?>())).Callback<IReadOnlyList<PromptTool>, IPromptToolCalls?>((tools, _) => offered = tools).Returns(Server().Object);
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns((IPromptEngine _, ProcessStartInfo _, string text, CancellationToken token) => Refusing(offered!, text, refused, id => identifier = id, token));

        Task<Answer> asking = session.Request<Answer>("rate it", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });
        Exception first = await refused.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAnyAsync<Exception>(() => asking);

        Assert.Contains("missing the property", first.Message);
        PromptTool respond = Assert.Single(offered!, tool => tool.Name == "respond");
        ArgumentException unknown = await Assert.ThrowsAsync<ArgumentException>(() => respond.Run(JsonDocument.Parse("""{"request_id":"rnone","answer":{}}""").RootElement, CancellationToken.None));
        Assert.Contains("rnone", unknown.Message);
        Assert.NotNull(identifier);
    }

    [Fact]
    public async Task AMixedRequest_WhileRespondingToADirectRequest_ThrowsAStateException()
    {
        PromptSession session = Session();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Answers("ask", () => Blocked(release.Task, () => Interlocked.Increment(ref started)));
        Task<string> asking = session.Request("ask");
        await Eventually(() => Volatile.Read(ref started) == 1);

        await Assert.ThrowsAsync<PromptException>(() => session.Request("mixed", new PromptRequestOptions { Mode = PromptRequestMode.Mixed }));

        release.SetResult();
        await asking;
    }

    [Fact]
    public async Task Request_UndefinedMode_IsRefused()
        => await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Session().Request("x", new PromptRequestOptions { Mode = (PromptRequestMode)9 }));

    private async IAsyncEnumerable<PromptEngineEvent> FailedTurn()
    {
        await Task.Yield();
        yield return Event(PromptEngineEventKind.Failed, "broke");
    }

    private async IAsyncEnumerable<PromptEngineEvent> CallingRespond(IReadOnlyList<PromptTool> tools, string text, [EnumeratorCancellation] CancellationToken cancellation)
    {
        string id = System.Text.RegularExpressions.Regex.Match(text, "Request (r[0-9a-f]{12}):").Groups[1].Value;
        PromptTool respond = tools.Single(tool => tool.Name == "respond");
        await respond.Run(JsonDocument.Parse($$$"""{"request_id":"{{{id}}}","answer":{"summary":"fine","score":4}}""").RootElement, cancellation);
        yield return Event(PromptEngineEventKind.Reply, "carrying on with my work");
    }

    private async IAsyncEnumerable<PromptEngineEvent> Refusing(IReadOnlyList<PromptTool> tools, string text, TaskCompletionSource<Exception> refused, Action<string> found, [EnumeratorCancellation] CancellationToken cancellation)
    {
        string id = System.Text.RegularExpressions.Regex.Match(text, "Request (r[0-9a-f]{12}):").Groups[1].Value;
        found(id);

        try
        {
            await tools.Single(tool => tool.Name == "respond").Run(JsonDocument.Parse($$$"""{"request_id":"{{{id}}}","answer":{"score":4}}""").RootElement, cancellation);
        }
        catch (ArgumentException exception)
        {
            refused.TrySetResult(exception);
        }

        yield return Event(PromptEngineEventKind.Reply, "could not answer");
    }
}
