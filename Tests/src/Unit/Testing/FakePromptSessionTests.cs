namespace Markwardt.LiveAi.Tests.Unit.Testing;

public sealed class FakePromptSessionTests
{
    private FakePromptSession Session()
        => new();

    [Fact]
    public async Task RepliesAreGivenInTheOrderTheyWereScripted()
    {
        FakePromptSession session = Session().Reply("one").Reply("two");

        Assert.Equal("one", await session.Request("a"));
        Assert.Equal("two", await session.Request("b"));
    }

    [Fact]
    public async Task WithoutDetails_TheCallsOfToolsAreOnlyInTheHistory()
    {
        FakePromptSession session = Session();
        session.Transient.IsDetailReported = false;
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        session.Transient.Tools.Add(PromptTool.Create<Question, string>("mine", "d", (_, _) => Task.FromResult("x")));
        session.Reply(new PromptDeltaEvent { Text = "o" }, new PromptToolCallEvent { Id = "1", Server = "liveai", Name = "scripted", Input = JsonElement.Parse("{}") }, new PromptMessageEvent { Text = "one" });

        await session.Request("go");
        await session.CallTool("mine");
        session.WriteOutput(new PromptToolOutputEvent { TaskId = "task-1", Text = "x" });

        Assert.DoesNotContain(recorder.Values, happened => happened.IsDetail);
        Assert.Contains(await session.GetHistory().ToListAsync(), entry => entry.Event is PromptToolCallEvent { Name: "scripted" });
    }

    [Fact]
    public async Task AServerThatFailed_CanBeMadeToWorkAgain()
    {
        FakePromptSession session = Session().FailServer("db").Reply("one").Reply("two");
        session.Transient.McpServers["db"] = PromptMcpServer.Stdio("db");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await session.Request("a");
        session.FailServer("db", isBroken: false);
        await session.Request("b");

        Assert.Equal([PromptServerState.Failed, PromptServerState.Connected], recorder.Values.OfType<PromptServerEvent>().Select(server => server.State));
    }

    [Fact]
    public async Task Model_FollowsTheCapabilityAndEffortAtEachPrompt()
    {
        FakePromptSession session = Session().Reply("a").Reply("b").Reply("c");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        Assert.Null(session.Model);

        await session.Request("one");
        session.Configuration.Model = PromptCapability.Max;
        await session.Request("two");
        await session.Request("three");

        Assert.Equal(new PromptRunning { Provider = PromptProvider.Claude, ModelId = "Fake Max", ModelName = "Fake Max", Effort = "high" }, session.Model);
        Assert.Equal(["Fake Balanced", "Fake Max"], recorder.Values.OfType<PromptModelEvent>().Select(change => change.Running.ModelName));
    }

    [Fact]
    public async Task InputThatIsNotRead_RunsAsTheNextWorkAfterAnInterrupt()
    {
        FakePromptSession session = Session().Hang().Reply("ok");
        session.ReadsSteeredInput = false;
        await session.Send("work");
        await Eventually(() => session.State == PromptSessionState.Working && session.Prompts.Count == 1);
        await session.Send("and this too");

        Assert.True(await session.Interrupt());
        await Eventually(() => session.State == PromptSessionState.Waiting);

        Assert.Equal(["work", "and this too"], session.Prompts.Select(prompt => prompt.Text));
        Assert.Empty(session.Prompts[0].Steered);
        session.Dispose();
    }

    [Fact]
    public async Task AMixedRequestIsAnsweredWithTheLastMessageOfTheWorkItIsMixedInto()
    {
        FakePromptSession session = Session().Reply(new Answer("fine", 2));

        Answer answer = await session.Request<Answer>("rate", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });

        Assert.Equal(new Answer("fine", 2), answer);
        Assert.NotNull(session.Prompts.Single().Schema);
    }

    [Fact]
    public async Task AMixedRequestIsAnsweredThroughTheRespondTool()
    {
        FakePromptSession session = Session().Reply("yes");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await session.Request("well?", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });

        await Eventually(() => recorder.Values.OfType<PromptToolResultEvent>().Any());
        PromptToolCallEvent call = Assert.Single(recorder.Values.OfType<PromptToolCallEvent>());
        Assert.Equal(("liveai", "respond", "yes"), (call.Server, call.Name, call.Input.GetProperty("answer").GetString()));
        Assert.True(call.IsAnswer);
        Assert.False(string.IsNullOrEmpty(call.Input.GetProperty("request_id").GetString()));
    }

    [Fact]
    public async Task AMixedRequestWithASchema_IsAnsweredWithAnObject()
    {
        FakePromptSession session = Session().Reply(new Answer("fine", 2));
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await session.Request<Answer>("rate", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });

        await Eventually(() => recorder.Values.OfType<PromptToolResultEvent>().Any());
        Assert.Equal(JsonValueKind.Object, Assert.Single(recorder.Values.OfType<PromptToolCallEvent>()).Input.GetProperty("answer").ValueKind);
    }

    [Fact]
    public async Task AMixedRequestWithoutDetails_ReportsNoCall()
    {
        FakePromptSession session = Session().Reply("yes");
        session.Transient.IsDetailReported = false;
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await session.Request("well?", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });
        await session.Delivered();

        Assert.DoesNotContain(recorder.Values, happened => happened is PromptToolCallEvent or PromptToolResultEvent);
    }

    [Fact]
    public async Task ATypedStart_GivesTheAnswerOfTheType()
    {
        FakePromptSession session = Session().Reply(new Answer("fine", 2));

        IPromptWork<Answer> work = session.Start<Answer>("rate");
        PromptResult<Answer> result = await work.Result;

        Assert.Equal((PromptEnd.Answered, new Answer("fine", 2)), (result.End, result.Value));
        Assert.Equal(result.Text, (await ((IPromptWork)work).Result).Text);
    }

    [Fact]
    public async Task ATypedStartThatIsAnsweredOtherwise_IsInvalidOutput()
    {
        FakePromptSession session = Session().Reply("not that");

        PromptResult<Answer> result = await session.Start<Answer>("rate").Result;

        Assert.Equal((PromptEnd.Failed, PromptFailureKind.InvalidOutput), (result.End, result.Failure!.Kind));
    }

    [Fact]
    public async Task AQuestion_ReportsItsEventsToTheWatcher()
    {
        FakePrompter prompter = new() { OnCreate = session => session.Reply("yes") };
        ConcurrentQueue<PromptEvent> seen = new();

        await prompter.Ask(new ClaudeSetup(), "well?", new PromptAskOptions { Watcher = seen.Enqueue });

        Assert.Contains(seen, happened => happened is PromptMessageEvent { Text: "yes" });
    }

    [Fact]
    public async Task ATypedResultThatWasReadBefore_StillTellsThatAToolWaitsForIt()
    {
        using ManualResetEventSlim release = new();
        FakePromptSession session = Session().ReplyWith(_ => Busy(release));
        IPromptWork<Answer> work = session.Start<Answer>("rate");
        _ = work.Result;
        Mock<IPromptPlace> place = new();

        await ToolCallScope.Run(place.Object, () =>
        {
            _ = work.Result;
            return Task.FromResult(true);
        }, null);
        release.Set();
        await work.Result;

        place.Verify(mock => mock.Lend(), Times.Once);
    }

    [Fact]
    public async Task ACancelledQuestion_DoesNotWaitForAWatcherThatIsBlocked()
    {
        using ManualResetEventSlim release = new();
        using CancellationTokenSource cancellation = new();
        FakePrompter prompter = new() { OnCreate = session => session.Reply("yes") };
        Action<PromptEvent> blocked = _ =>
        {
            cancellation.Cancel();
            release.Wait();
        };

        Task asking = prompter.Ask(new ClaudeSetup(), "well?", new PromptAskOptions { Watcher = blocked }, cancellation.Token);

        try
        {
            await Task.WhenAny(asking).WaitAsync(TimeSpan.FromMinutes(1));
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task ASessionOfAnAccount_IsListedWithIt()
    {
        FakePrompter prompter = new();
        prompter.Accounts.Set(new ClaudeSetup { Account = "/accounts/work" }, new PromptAccount());
        await prompter.Create(new ClaudeSetup { Account = "/accounts/work" });

        Assert.Equal("/accounts/work", Assert.Single(await prompter.List()).Account);
    }

    [Fact]
    public async Task AToolThatIsTooOld_IsToldByTheStatus()
    {
        FakePrompter prompter = new();
        prompter.Tools.Version = new Version(1, 0);
        prompter.Tools.LowestVersion = new Version(2, 0);

        PromptToolStatus status = await prompter.GetStatus(new ClaudeSetup());

        Assert.Equal((PromptFailureKind.ToolMissing, "unsupported_version", new Version(2, 0)), (status.Failure!.Kind, status.Failure.Code, status.LowestVersion));
    }

    [Fact]
    public async Task AnInterruptDoesNotWaitForAScriptThatIsStillBusy()
    {
        ManualResetEventSlim release = new();
        FakePromptSession session = Session().ReplyWith(_ => Busy(release));
        await session.Send("work");
        await Eventually(() => session.State == PromptSessionState.Working && session.Prompts.Count == 1);

        await session.Interrupt().WaitAsync(TimeSpan.FromSeconds(10));
        await Eventually(() => session.State == PromptSessionState.Waiting);

        release.Set();
    }

    private IEnumerable<PromptEvent> Busy(ManualResetEventSlim release)
    {
        release.Wait();
        yield return new PromptMessageEvent { Text = "late" };
    }

    [Fact]
    public async Task AMixedRequestWhoseAnswerDoesNotFollowItsSchemaFails()
    {
        FakePromptSession session = Session().Reply("no json");

        Assert.Equal("no json", (await PromptAssert.Fails(PromptFailureKind.InvalidOutput, () => session.Request<Answer>("rate", new PromptRequestOptions { Mode = PromptRequestMode.Mixed }))).Output);
    }

    [Fact]
    public async Task AMixedRequestThatStillWaitsWhenTheSessionIsDisposedOfFails()
    {
        FakePromptSession session = Session().Hang();
        session.ReadsSteeredInput = false;
        await session.Send("work");
        await Eventually(() => session.State == PromptSessionState.Working && session.Prompts.Count == 1);
        Task<string> waiting = session.Request("later", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });

        session.Dispose();

        await Assert.ThrowsAnyAsync<Exception>(() => waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(waiting.Exception?.InnerException is TimeoutException);
        Assert.True(waiting.IsCompleted);
    }

    private async Task Eventually(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task AnObjectIsAnsweredAsJsonWhichIsWhatAStructuredAnswerIs()
    {
        FakePromptSession session = Session().Reply(new Answer("fine", 3));

        Answer answer = await session.Request<Answer>("rate");

        Assert.Equal(new Answer("fine", 3), answer);
        Assert.NotNull(session.Prompts.Single().Schema);
    }

    [Fact]
    public async Task EventsAreReportedAsScripted()
    {
        PromptEvent call = new PromptToolCallEvent { Id = "1", Name = "read_file", Server = "liveai" };
        PromptEvent usage = new PromptUsageEvent { Usage = new PromptUsage { InputTokens = 5 } };
        FakePromptSession session = Session().Reply(new PromptMessageEvent { Text = "hi" }, call, usage).Reply(call);

        List<PromptEvent> events = await session.EventList("go");
        List<PromptEvent> single = await session.EventList("go");

        Assert.Equal<PromptEvent>([new PromptMessageEvent { Text = "hi" }, call, usage], events);
        Assert.Equal([call], single);
    }

    [Fact]
    public async Task UsageAddsUpOverThePrompts()
    {
        PromptEvent usage = new PromptUsageEvent { Usage = new PromptUsage { InputTokens = 60, OutputTokens = 40 } };
        FakePromptSession session = Session().ReplyWith(_ => [new PromptMessageEvent { Text = "ok" }, usage]);

        await session.Request("one");
        await session.Request("two");

        Assert.Equal(200, session.Usage.InputTokens + session.Usage.OutputTokens);
        Assert.Equal(2, session.Prompts.Count);
    }

    [Fact]
    public async Task EveryPromptIsRecordedWithWhatTheRequestAskedForAndTheSessionsSettings()
    {
        FakePromptSession session = Session().Reply("ok");
        PromptAttachment file = new() { Name = "a.png", MediaType = "image/png", Content = new byte[] { 1 } };
        session.Configuration.Effort = PromptEffort.High;

        await session.Request("look\n\nmore", new PromptRequestOptions { Attachments = [file] });
        FakePrompt prompt = session.Prompts.Single();

        Assert.Equal("look\n\nmore", prompt.Text);
        Assert.Equal([file], prompt.Attachments);
        Assert.Equal((PromptCapability.Balanced, PromptEffort.High), (prompt.Model.Capability, prompt.Effort.Effort!.Value));
        Assert.True(DateTimeOffset.UtcNow - prompt.Time < TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task APromptWithoutAScriptedAnswerFailsAndSaysWhichPrompt()
    {
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Session().Request("unscripted question"));

        Assert.Contains("unscripted question", exception.Message);
    }

    [Fact]
    public async Task ReplyWithAnswersWhatIsNotScriptedFromThePrompt()
    {
        FakePromptSession session = Session().Reply("first").ReplyWith(prompt => [new PromptMessageEvent { Text = prompt.Text.ToUpperInvariant() }]);

        Assert.Equal("first", await session.Request("a"));
        Assert.Equal("B", await session.Request("b"));
        Assert.Equal("C", await session.Request("c"));
    }

    [Fact]
    public async Task AFailureIsThrownAndTheNextPromptGetsTheNextScriptedAnswer()
    {
        FakePromptSession session = Session().Fail("rate limited").Fail("overloaded").Reply("finally");

        await Assert.ThrowsAsync<PromptException>(() => session.Request("go"));
        await Assert.ThrowsAsync<PromptException>(() => session.Request("go"));
        string answer = await session.Request("go");

        Assert.Equal("finally", answer);
        Assert.Equal(3, session.Prompts.Count);
        await Assert.ThrowsAsync<ArgumentException>(() => Session().Fail(new ArgumentException("bad")).Request("x"));
    }

    [Fact]
    public async Task AScriptedFailureOfAKindIsCarriedByTheExceptionAndTheEvent()
    {
        PromptFailure limit = new() { Kind = PromptFailureKind.UsageLimit, Message = "used up" };
        FakePromptSession session = Session().Fail(limit).Fail(limit);
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => session.Request("go"));
        await session.Send("go");
        for (int attempt = 0; attempt < 400 && !recorder.Values.OfType<PromptFailureEvent>().Any(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.Same(limit, exception.Failure);
        Assert.Same(limit, recorder.Values.OfType<PromptFailureEvent>().First().Failure);
    }

    [Fact]
    public async Task ASessionWithAClockRecordsItsTimeOnThePrompts()
    {
        ManualTime clock = new();
        FakePromptSession session = new(time: clock);
        session.Reply("ok");
        DateTimeOffset started = clock.GetUtcNow();

        await session.Request("go");

        Assert.Equal(started, Assert.Single(session.Prompts).Time);
    }

    [Fact]
    public void ConfigureWorksLikeTheRealOneAndRejectsWhatItRejects()
    {
        FakePromptSession session = Session();
        PromptTool tool = PromptTool.Create<Question, string>("mine", "d", (_, _) => Task.FromResult("x"));

        session.Configuration.Effort = PromptEffort.Low;
        session.Configuration.Instructions = "Be brief.";
        session.Configuration.Instructions = "Be brief.";
        session.Transient.Tools.Add(tool);
        session.Transient.McpServers["db"] = PromptMcpServer.Http("https://example.com/mcp");

        Assert.Equal(PromptEffort.Low, session.Configuration.Effort.Effort!.Value);
        Assert.Equal("Be brief.", session.Configuration.Instructions);
        Assert.Equal([tool], session.Transient.Tools);
        Assert.Throws<ArgumentException>(() => session.Transient.Tools.Add(PromptTool.Create<Question, string>("read_file", "d", (_, _) => Task.FromResult("x"))));
        Assert.Equal([tool], session.Transient.Tools);
    }

    [Fact]
    public async Task AForkHasTheConversationTheConfigurationAndTheScriptButGoesItsOwnWay()
    {
        FakePromptSession session = Session().Reply("first").Reply("shared");
        session.Configuration.Instructions = "origin";
        await session.Request("one");

        FakePromptSession fork = (FakePromptSession)await session.Fork();
        fork.Reply("only fork");

        Assert.NotEqual(session.Id, fork.Id);
        Assert.Equal("origin", fork.Configuration.Instructions);
        Assert.Equal(2, (await fork.GetHistory().Take(10).ToListAsync()).Count);
        Assert.Equal("shared", await fork.Request("two"));
        Assert.Equal("shared", await session.Request("two"));
        Assert.Equal(["one", "two"], session.Prompts.Select(prompt => prompt.Text));
        Assert.Equal(["one", "two"], fork.Prompts.Select(prompt => prompt.Text));
        Assert.Equal(PromptUsageZero, fork.Usage);
    }

    private PromptUsage PromptUsageZero => new();

    [Fact]
    public async Task HistoryShowsThePromptsAndWhatTheAiDidNewestFirstAndCanBePaged()
    {
        FakePromptSession session = Session().Reply(new PromptMessageEvent { Text = "reading" }, new PromptToolCallEvent { Id = "1", Name = "read_file", Input = JsonElement.Parse("""{"path":"a"}""") }, new PromptToolResultEvent { Id = "1", Output = "file" }, new PromptMessageEvent { Text = "done" });
        await session.Request("go");

        IReadOnlyList<PromptHistoryEntry> all = await session.GetHistory().Take(100).ToListAsync();
        IReadOnlyList<PromptHistoryEntry> newest = await session.GetHistory().Take(2).ToListAsync();
        IReadOnlyList<PromptHistoryEntry> older = await session.GetHistory(newest[^1].Point).Take(100).ToListAsync();
        IReadOnlyList<PromptHistoryEntry> newer = await session.GetHistory().NewerThan(all[^1].Point).Take(100).ToListAsync();

        Assert.Equal(["done", "file", """{"path":"a"}""", "reading", "go"], all.Select(entry => entry.Text));
        Assert.Equal([typeof(PromptMessageEvent), typeof(PromptToolResultEvent), typeof(PromptToolCallEvent), typeof(PromptMessageEvent), typeof(PromptInputEvent)], all.Select(entry => entry.Event.GetType()));
        Assert.Equal("read_file", Assert.IsType<PromptToolCallEvent>(all[2].Event).Name);
        Assert.Equal(["done", "file"], newest.Select(entry => entry.Text));
        Assert.Equal(["""{"path":"a"}""", "reading", "go"], older.Select(entry => entry.Text));
        Assert.Equal(all.Take(4).Select(entry => entry.Text), newer.Select(entry => entry.Text));
        Assert.Empty(await Session().GetHistory().Take(5).ToListAsync());
    }

    [Fact]
    public void TheSessionTellsItsKeyAndHasAnIdentifier()
    {
        FakePromptSession plain = new();
        FakePromptSession keyed = new(apiKey: "k");

        Assert.Null(plain.ApiKey);
        Assert.Equal("k", keyed.ApiKey);
        Assert.Matches("^[0-9a-f]{32}$", plain.Id);
    }

    [Fact]
    public async Task Compact_IsCountedAndGetContextReportsWhatTheTestSet()
    {
        FakePromptSession session = Session();

        Assert.Equal(new PromptContext { Tokens = 0 }, await session.GetContext());
        session.Context = new PromptContext { Tokens = 50, Limit = 200 };
        await session.Compact();
        await session.Compact();

        Assert.Equal(2, session.Compactions);
        Assert.Equal(0.25, (await session.GetContext()).Used);
    }

    [Fact]
    public async Task ARequestWithANote_DeliversItWithThePromptAndSendTakesRequestOptionsToo()
    {
        FakePromptSession session = Session().Reply("a").Reply("b");

        await session.Request("first", new PromptRequestOptions { Notes = ["one"] });
        await session.Send("second", new PromptRequestOptions { Notes = ["two"], Mode = PromptRequestMode.Direct });
        await Eventually(() => session.State == PromptSessionState.Waiting && session.Prompts.Count == 2);

        Assert.Equal(["one"], session.Prompts[0].Notes);
        Assert.Equal(["two"], session.Prompts[1].Notes);
    }

    [Fact]
    public async Task TheCache_IsEmptyAtFirstOwnToEachSessionAndLostWhenTheSessionIsDisposed()
    {
        FakePromptSession session = Session().Reply("x");
        await session.Workspace.WriteText(".liveai-session/a.txt", "kept");
        await session.Workspace.WriteText(".liveai-temp/b.txt", "kept too");

        FakePromptSession fork = (FakePromptSession)await session.Fork();

        Assert.Equal("kept", await session.Workspace.ReadText(".liveai-session/a.txt"));
        Assert.Empty(await fork.Workspace.List(".liveai-session").ToListAsync());
        Assert.Empty(await fork.Workspace.List(".liveai-temp").ToListAsync());
        await session.DisposeAsync();
        Assert.Empty(await session.Workspace.List(".liveai-session").ToListAsync());
        Assert.Empty(await session.Workspace.List(".liveai-temp").ToListAsync());
    }

    [Theory]
    [InlineData(PromptProvider.Claude, 1)]
    [InlineData(PromptProvider.Codex, 2)]
    public async Task InputSentToRunningWork_IsRecordedWithItsNotesAndItsFilesWhereTheToolTakesThem(PromptProvider provider, int prompts)
    {
        await using FakePromptSession session = new FakePromptSession(provider: provider).Hang().Reply("ok");
        PromptAttachment file = new() { Name = "a.png", MediaType = "image/png", Content = new byte[] { 1 } };
        await session.Send("work");
        await Eventually(() => session.State == PromptSessionState.Working && session.Prompts.Count == 1);

        await session.Send("and this", new PromptSendOptions { Notes = ["the build passes"] });
        await session.Send("and that", new PromptSendOptions { Attachments = [file] });

        FakePrompt work = session.Prompts.Single();
        Assert.Equal(["the build passes"], work.SteeredNotes);
        Assert.Equal(prompts == 1 ? ["and this", "and that"] : ["and this"], work.Steered);
        Assert.Equal(prompts == 1 ? [file] : [], work.SteeredAttachments);
        await session.Interrupt();
        await Eventually(() => session.State == PromptSessionState.Waiting);
        Assert.Equal(prompts, session.Prompts.Count);
    }

    [Fact]
    public async Task WhatWasWrittenBeforeAnInterrupt_IsNoAnswerToAMixedRequest()
    {
        await using FakePromptSession session = new FakePromptSession().AnswerWith((_, cancellation) => Partly(cancellation));
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        Task<string> request = session.Request("go", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });
        await Eventually(() => recorder.Values.OfType<PromptMessageEvent>().Any());

        await session.Interrupt();

        Assert.Equal("partial", (await PromptAssert.Fails(PromptFailureKind.Interrupted, () => request)).Output);
    }

    [Theory]
    [InlineData(false, PromptRequestMode.Direct)]
    [InlineData(true, PromptRequestMode.Direct)]
    [InlineData(true, PromptRequestMode.Mixed)]
    public async Task ARequestThatIsEnded_SaysHowAndHasWhatWasWritten(bool closing, PromptRequestMode mode)
    {
        await using FakePromptSession session = new FakePromptSession().AnswerWith((_, cancellation) => Partly(cancellation));
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        Task<string> request = session.Request("go", new PromptRequestOptions { Mode = mode });
        await Eventually(() => recorder.Values.OfType<PromptMessageEvent>().Any());

        if (closing)
        {
            session.Dispose();
        }
        else
        {
            await session.Interrupt();
        }

        Assert.Equal("partial", (await PromptAssert.Fails(closing ? PromptFailureKind.Disposed : PromptFailureKind.Interrupted, () => request)).Output);
    }

    [Fact]
    public async Task Switch_TakesTheKeyOfTheSetupAndARewindPastItTheEarlierOne()
    {
        FakePrompter prompter = new() { OnCreate = session => session.Reply("one") };
        await using FakePromptSession session = (FakePromptSession)await prompter.Create(new ClaudeSetup { ApiKey = "old" });
        await session.Request("first");

        await session.Switch(new CodexSetup { ApiKey = "new" });
        Assert.Equal((PromptProvider.Codex, "new"), (session.Provider, session.ApiKey));

        await session.Rewind((await session.GetHistory().ToListAsync())[0].Point);
        Assert.Equal((PromptProvider.Claude, "old"), (session.Provider, session.ApiKey));
    }

    private async IAsyncEnumerable<PromptEvent> Partly([EnumeratorCancellation] CancellationToken cancellation)
    {
        yield return new PromptMessageEvent { Text = "partial" };
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellation);
    }

    [Fact]
    public async Task CallTool_RunsAToolOfTheApplicationAndReportsIt()
    {
        FakePromptSession session = Session();
        Recorder<PromptEvent> recorder = new();
        session.Watch(recorder.Add);
        session.Transient.Tools.Add(PromptTool.Create<Details, string>("note", "n", (input, call, _) =>
        {
            call.Output.Report("writing");
            return Task.FromResult($"got {input.Note}");
        }));

        PromptToolResult result = await session.CallTool("note", """{"note":"x"}""");

        Assert.Equal(("got x", false), (result.Text, result.IsError));
        await recorder.Until(values => values.OfType<PromptToolResultEvent>().Any());
        Assert.Collection(
            recorder.Values,
            happened => Assert.Equal(("call-1", "liveai", "note"), (Assert.IsType<PromptToolCallEvent>(happened).Id, ((PromptToolCallEvent)happened).Server, ((PromptToolCallEvent)happened).Name)),
            happened => Assert.Equal(new PromptToolOutputEvent { CallId = "call-1", Text = "writing" }, happened),
            happened => Assert.Equal(new PromptToolResultEvent { Id = "call-1", Output = "got x" }, happened));
    }

    [Fact]
    public async Task CallTool_GivesMistakesAndFailuresAsTheAiSeesThem()
    {
        FakePromptSession session = Session();
        bool ran = false;
        session.Transient.Tools.Add(PromptTool.Create<Details, string>("note", "n", (_, _) =>
        {
            ran = true;
            throw new InvalidOperationException("broke");
        }));

        PromptToolResult wrong = await session.CallTool("note", """{"note":5}""");
        Assert.False(ran);
        PromptToolResult broken = await session.CallTool("note", """{"note":"x"}""");

        Assert.True(wrong.IsError);
        Assert.Contains("do not fit its input schema", wrong.Text, StringComparison.Ordinal);
        Assert.Equal((true, "broke"), (broken.IsError, broken.Text));
        await Assert.ThrowsAsync<ArgumentException>(() => session.CallTool("other"));
        await Assert.ThrowsAsync<ArgumentException>(() => session.CallTool("note", "[]"));
    }

    [Fact]
    public async Task CallTool_IsCancelledByAnInterruptAndByTheEndOfTheSession()
    {
        FakePromptSession session = Session().Hang();
        session.Transient.Tools.Add(PromptTool.Create("wait", "w", async cancellation =>
        {
            await Task.Delay(Timeout.Infinite, cancellation);
            return "never";
        }));
        await session.Send("work");
        await Eventually(() => session.State == PromptSessionState.Working && session.Prompts.Count == 1);

        Task<PromptToolResult> first = session.CallTool("wait");
        await session.Interrupt();
        Assert.Equal("The call was cancelled.", (await first.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        Task<PromptToolResult> second = session.CallTool("wait");
        session.Dispose();

        Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(10))).IsError);
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.CallTool("wait"));
    }

    [Fact]
    public async Task WriteOutput_IsReported()
    {
        FakePromptSession session = Session();
        Recorder<PromptEvent> recorder = new();
        session.Watch(recorder.Add);

        session.WriteOutput(new PromptToolOutputEvent { TaskId = "task-1", Text = "line" });

        await recorder.Until(values => values.OfType<PromptToolOutputEvent>().Any());
        Assert.Equal(new PromptToolOutputEvent { TaskId = "task-1", Text = "line" }, Assert.Single(recorder.Values));
    }

    [Fact]
    public async Task Reply_WithGeneratedCode_WritesTheObjectAsTheSessionReadsIt()
    {
        FakePromptSession session = Session().Reply(new Answer("x", 1), GeneratedJson.Default.Answer);

        Assert.Equal(new Answer("x", 1), await session.Request("a", GeneratedJson.Default.Answer));
    }
}
