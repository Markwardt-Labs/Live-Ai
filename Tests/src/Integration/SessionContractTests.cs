namespace Markwardt.LiveAi.Tests.Integration;

/// <summary>
/// What a session does whether it is fake or real, so that a test an application writes with the fake holds for the real one. A difference is a fault of one of the two.
/// </summary>
[Collection("Processes")]
public sealed class SessionContractTests : IAsyncLifetime
{
    public static TheoryData<string> Kinds => ["fake", "real"];

    public static TheoryData<string, bool> Closings => new() { { "fake", false }, { "fake", true }, { "real", false }, { "real", true } };

    private readonly List<IPromptSession> open = [];

    private SessionHarness? harness;

    private SessionHarness Harness => harness!;

    private TimeSpan Limit { get; } = TimeSpan.FromSeconds(30);

    private PromptRequestOptions Mixed { get; } = new() { Mode = PromptRequestMode.Mixed };

    private PromptRequestOptions Forked { get; } = new() { Mode = PromptRequestMode.Fork };

    private PromptRequestOptions Queued { get; } = new() { Mode = PromptRequestMode.Queued };

    public Task InitializeAsync()
        => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (IPromptSession session in open)
        {
            await session.DisposeAsync().AsTask().WaitAsync(Limit);
        }

        if (harness is not null)
        {
            await harness.DisposeAsync();
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ADirectRequest_IsAnsweredAndReportsItsStatesAndEvents(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);

        Assert.Equal("re:mk-say-alpha", await Ask(session, "mk-say-alpha"));

        // Without a wait, as everything it caused was delivered before it returned.
        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.Equal([PromptSessionState.Responding, PromptSessionState.Waiting], States(recorder));
        Assert.Equal(["re:mk-say-alpha"], Messages(recorder));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Events_GiveWhatAWatcherIsCalledWithAndEndWithTheSession(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = Record(session);
        IAsyncEnumerable<PromptEvent> events = session.Events();

        await Ask(session, "mk-say-beta");
        await Assert.ThrowsAsync<PromptException>(() => Ask(session, "mk-fail-gamma"));
        await session.DisposeAsync();

        List<PromptEvent> read = await events.ToListAsync().AsTask().WaitAsync(Limit);
        Assert.Equal(recorder.Values, read);
        Assert.Contains(read, happened => happened is PromptMessageEvent { Text: "re:mk-say-beta" });
        Assert.DoesNotContain(read, happened => happened is PromptMessageEvent { Text: "re:mk-say-alpha" });
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ASlowWatcher_IsWaitedForAndOneThatAsksIsNot(string kind)
    {
        IPromptSession session = await Create(kind);
        List<string> heard = [];
        TaskCompletionSource<string> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using (session.Watch(happened =>
        {
            Thread.Sleep(50);

            if (happened is PromptMessageEvent message)
            {
                heard.Add(message.Text);
            }
        }))
        {
            await Ask(session, "mk-say-alpha");
            Assert.Equal(["re:mk-say-alpha"], heard);
        }

        session.Watch(happened =>
        {
            if (happened is PromptStateEvent { State: PromptSessionState.Waiting } && !asked.Task.IsCompleted)
            {
                asked.TrySetResult(session.Request("mk-say-gamma").WaitAsync(Limit).GetAwaiter().GetResult());
            }
        });

        await Ask(session, "mk-say-beta");

        Assert.Equal("re:mk-say-gamma", await asked.Task.WaitAsync(Limit));
        Assert.Equal(["re:mk-say-alpha"], heard);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Work_IsTheSameForTheEventsOfAPromptOnly(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);

        await Ask(session, "mk-say-alpha");
        await Assert.ThrowsAsync<PromptException>(() => Ask(session, "mk-fail-beta"));
        await session.Send("mk-say-gamma");
        await Until(() => States(recorder).Count == 6);

        string?[] works = [.. recorder.Values.Where(happened => happened is not PromptStateEvent).Select(happened => happened.Work).Distinct()];
        Assert.Equal(3, works.Length);
        Assert.All(works, Assert.NotNull);
        Assert.Equal(works, recorder.Values.Where(happened => happened is PromptMessageEvent or PromptFailureEvent).Select(happened => happened.Work).Distinct());
        Assert.All(recorder.Values.OfType<PromptStateEvent>(), change => Assert.Null(change.Work));
        Assert.All(await History(session), entry => Assert.Null(entry.Event.Work));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WhileASessionResponds_InputWaitsAndRequestsAreRefused(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        Task<string> held = session.Request("mk-work-alpha", new PromptRequestOptions { Notes = ["mk-note-first"] });
        await Busy();

        Assert.Equal(PromptSessionState.Responding, session.State);
        await PromptAssert.Fails(PromptFailureKind.WrongState, () => session.Request("mk-say-beta"), "session_busy");
        await PromptAssert.Fails(PromptFailureKind.WrongState, () => session.Request("mk-say-beta", Mixed), "session_busy");
        await PromptAssert.Fails(PromptFailureKind.WrongState, () => session.Switch(Harness.Other), "session_busy");

        await session.Send("mk-say-beta", new PromptSendOptions { Notes = ["mk-note-second"] }).WaitAsync(Limit);
        Assert.Equal(PromptSessionState.Responding, session.State);

        Harness.Release();
        Assert.Equal("re:mk-work-alpha", await held.WaitAsync(Limit));
        await Until(() => States(recorder).Count == 4);
        Assert.Equal([PromptSessionState.Responding, PromptSessionState.Waiting, PromptSessionState.Working, PromptSessionState.Waiting], States(recorder));
        Assert.Equal(["re:mk-work-alpha", "re:mk-say-beta"], Messages(recorder));
        Assert.Equal(["mk-work-alpha", "mk-say-beta"], await Inputs(session));
        Assert.Equal((1, 1), (Told("mk-note-first"), Told("mk-note-second")));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Send_StartsWorkWhoseEventsAreReported(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);

        await session.Send("mk-say-alpha");

        await Until(() => States(recorder).Count == 2);
        Assert.Equal([PromptSessionState.Working, PromptSessionState.Waiting], States(recorder));
        Assert.Equal(["re:mk-say-alpha"], Messages(recorder));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Send_WhileTheSessionWorks_GoesIntoTheWorkAndTheHistory(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        await session.Send("mk-hold-alpha");
        await Busy();

        await PromptAssert.Fails(PromptFailureKind.WrongState, () => session.Request("mk-say-gamma"), "session_busy");
        await PromptAssert.Fails(PromptFailureKind.WrongState, () => session.Switch(Harness.Other), "session_busy");
        await session.Send("mk-say-beta");
        Harness.Release();

        await Until(() => States(recorder).Count == 2);
        Assert.Equal([PromptSessionState.Working, PromptSessionState.Waiting], States(recorder));
        Assert.Equal(["re:mk-say-beta"], Messages(recorder));
        Assert.Equal(["mk-hold-alpha", "mk-say-beta", "re:mk-say-beta"], await Said(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Send_RightAfterAnother_IsOnePieceOfWorkWithIt(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);

        // The second is there before the first reaches the AI, or goes into the work.
        await session.Send("mk-hold-alpha");
        await session.Send("mk-hold-beta");
        await Busy();
        await session.Send("mk-say-gamma");
        Harness.Release();

        await Until(() => States(recorder).Count == 2);
        Assert.Equal(["mk-hold-alpha", "mk-hold-beta", "mk-say-gamma"], (await Inputs(session)).Order());
        Assert.Single(Messages(recorder));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AMixedRequest_IsAnsweredByTheWorkItStarts(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        Task<Word> request = session.Request<Word>("mk-work-alpha", Mixed);
        await Busy();

        Assert.Equal(PromptSessionState.Working, session.State);
        await Harness.Answer("mk-work-alpha", """{"word":"mixed"}""");

        Assert.Equal(new Word("mixed"), await request.WaitAsync(Limit));
        await Until(() => States(recorder).Count == 2);
        Assert.Equal([PromptSessionState.Working, PromptSessionState.Waiting], States(recorder));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AMixedRequest_WhileTheSessionWorks_IsAnsweredFromThatWork(string kind)
    {
        IPromptSession session = await Create(kind);
        await session.Send("mk-hold-alpha");
        await Busy();

        Task<string> request = session.Request("mk-say-beta", Mixed);
        await Harness.Answer("mk-say-beta", "mixed");

        Assert.Equal("mixed", await request.WaitAsync(Limit));
        await Until(() => session.State == PromptSessionState.Waiting);
        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AMixedRequest_WhoseWorkIsInterruptedOrFails_Fails(string kind)
    {
        IPromptSession session = await Create(kind);
        Task<string> interrupted = session.Request("mk-hold-alpha", Mixed);
        await Busy();

        Assert.True(await session.Interrupt());

        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => interrupted.WaitAsync(Limit));
        await Until(() => session.State == PromptSessionState.Waiting);
        await Assert.ThrowsAsync<PromptException>(() => session.Request("mk-fail-beta", Mixed).WaitAsync(Limit));
        await Until(() => session.State == PromptSessionState.Waiting);
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AForkRequest_LeavesTheSessionAloneAlsoWhileItWorks(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = Record(session);

        Assert.Equal("re:mk-say-beta", await session.Request("mk-say-beta", Forked).WaitAsync(Limit));
        Assert.Equal(new Word("mk-json-beta"), await session.Request<Word>("mk-json-beta", Forked).WaitAsync(Limit));
        await Assert.ThrowsAsync<PromptException>(() => session.Request("mk-fail-beta", Forked).WaitAsync(Limit));
        Assert.Equal(PromptSessionState.Waiting, session.State);

        await session.Send("mk-work-gamma");
        await Busy();
        Assert.Equal("re:mk-say-delta", await session.Request("mk-say-delta", Forked).WaitAsync(Limit));
        Assert.Equal(PromptSessionState.Working, session.State);
        Harness.Release();

        await Until(() => States(recorder).Count == 2);
        Assert.Equal(["re:mk-work-gamma"], Messages(recorder));
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
        Assert.Equal(["mk-say-alpha", "mk-work-gamma"], await Inputs(session));
        Assert.Single(await Harness.Prompter.List());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Interrupt_FailsTheRequestAndTheConversationGoesOn(string kind)
    {
        IPromptSession session = await Create(kind);
        Assert.False(await session.Interrupt());
        await Ask(session, "mk-say-alpha");
        Assert.False(await session.Interrupt());
        Recorder<PromptEvent> recorder = Record(session);
        Task<string> held = session.Request("mk-hold-beta");
        await Busy();

        Assert.True(await session.Interrupt());

        Assert.Null((await PromptAssert.Fails(PromptFailureKind.Interrupted, () => held.WaitAsync(Limit))).Output);
        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        await Until(() => States(recorder).Count == 4);
        Assert.Single(recorder.Values.OfType<PromptInterruptedEvent>());
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
        Assert.Equal(["mk-say-alpha", "re:mk-say-alpha", "mk-hold-beta", "mk-say-gamma", "re:mk-say-gamma"], await Said(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Interrupt_OfARequestWithASchema_LeavesNoAnswer(string kind)
    {
        IPromptSession session = await Create(kind);
        Task<Word> held = session.Request<Word>("mk-hold-alpha");
        await Busy();

        Assert.True(await session.Interrupt());

        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => held.WaitAsync(Limit));
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ACancelledRequest_ThrowsAndTheSessionGoesOn(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = Record(session);
        using CancellationTokenSource cancellation = new();
        Task<string> held = session.Request("mk-hold-beta", null, cancellation.Token);
        await Busy();

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => held.WaitAsync(Limit));
        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        await Until(() => States(recorder).Count == 4);
        Assert.DoesNotContain(recorder.Values, output => output is PromptInterruptedEvent or PromptFailureEvent);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AFailure_IsThrownAndReportedAndTheConversationGoesOn(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = Record(session);

        PromptException thrown = await Assert.ThrowsAsync<PromptException>(() => Ask(session, "mk-fail-beta"));
        await Until(() => States(recorder).Count == 2);
        Assert.Same(thrown.Failure, Assert.Single(recorder.Values.OfType<PromptFailureEvent>()).Failure);
        await session.Send("mk-fail-gamma");
        await Until(() => States(recorder).Count == 4);

        Assert.Equal(2, recorder.Values.OfType<PromptFailureEvent>().Count());
        await Ask(session, "mk-say-delta");
        Assert.Equal(["mk-say-alpha", "mk-fail-beta", "mk-fail-gamma", "mk-say-delta"], await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Notes_AreToldOnceWithTheInputTheyCameWith(string kind)
    {
        IPromptSession session = await Create(kind);

        await Ask(session, "mk-say-alpha", new() { Notes = ["the build passes"] });
        Assert.Equal(1, Told("the build passes"));
        await session.Send("mk-hold-beta", new PromptSendOptions { Notes = ["the disk is full"] });
        await Busy();
        Assert.Equal(1, Told("the disk is full"));
        await session.Send("mk-say-gamma", new PromptRequestOptions { Notes = ["the disk is empty"], Mode = PromptRequestMode.Direct });
        await Until(() => Told("the disk is empty") == 1);
        Harness.Release();
        await Until(() => session.State == PromptSessionState.Waiting);
        await Ask(session, "mk-say-delta");

        Assert.Equal((1, 1, 1), (Told("the build passes"), Told("the disk is full"), Told("the disk is empty")));
        Assert.DoesNotContain(await Texts(session), text => text.Contains("the disk", StringComparison.Ordinal) && !text.Contains("mk-", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WhatCannotBeAsked_IsRefusedBeforeAnythingHappens(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        PromptAttachment sound = new() { Name = "a.bin", MediaType = "application/octet-stream", Content = new byte[] { 1 } };

        foreach (PromptRequestMode mode in (PromptRequestMode[])[PromptRequestMode.Direct, PromptRequestMode.Mixed])
        {
            PromptRequestOptions options = new() { Mode = mode, Notes = ["never told"] };
            await Assert.ThrowsAsync<ArgumentException>(() => Ask(session, "mk-say-alpha", options with { Schema = Schema("""{"type":"array"}""") }));
            await Assert.ThrowsAsync<ArgumentException>(() => Ask(session, "mk-say-alpha", options with { Schema = Schema("""{"type":["object","null"]}""") }));
            await Assert.ThrowsAsync<ArgumentException>(() => Ask(session, "mk-say-alpha", options with { Schema = Schema("""{"type":"object","allOf":[{"$ref":"#"}]}""") }));
            await Assert.ThrowsAsync<ArgumentException>(() => Ask(session, "mk-say-alpha", options with { Notes = [" "] }));
            await PromptAssert.Fails(PromptFailureKind.Unsupported, () => Ask(session, "mk-say-alpha", options with { Attachments = [sound] }));
        }

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Ask(session, "mk-say-alpha", new() { Mode = (PromptRequestMode)99 }));
        await Assert.ThrowsAsync<ArgumentException>(() => session.Send("mk-say-alpha", new PromptSendOptions { Notes = [" "] }));
        await PromptAssert.Fails(PromptFailureKind.Unsupported, () => session.Send("mk-say-alpha", new PromptSendOptions { Notes = ["never told"], Attachments = [sound] }));

        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
        await Until(() => States(recorder).Count == 2);
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
        Assert.Equal(["mk-say-beta"], await Inputs(session));
        Assert.Equal(0, Told("never told"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task StructuredOutput_FollowsItsSchemaOrFails(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);

        Assert.Equal(new Word("mk-json-alpha"), await session.Request<Word>("mk-json-alpha").WaitAsync(Limit));
        PromptException wrong = await Assert.ThrowsAsync<PromptException>(() => session.Request<Word>("mk-wrong-beta").WaitAsync(Limit));

        Assert.Contains("$.word", wrong.Message, StringComparison.Ordinal);
        await Until(() => States(recorder).Count == 4);
        Assert.Single(recorder.Values.OfType<PromptFailureEvent>());
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Model_IsReportedWhenItChanges(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        Assert.Null(session.Model);

        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");
        PromptRunning? model = session.Model;
        session.Configuration.Model = PromptCapability.Fast;
        await Ask(session, "mk-say-gamma");

        Assert.Equal((PromptProvider.Claude, "high"), (model?.Provider, model?.Effort));
        Assert.NotEqual(model, session.Model);
        Assert.Equal([model, session.Model], recorder.Values.OfType<PromptModelEvent>().Select(change => change.Running));
    }

    [Theory]
    [MemberData(nameof(Closings))]
    public async Task Closing_CancelsTheWorkAndFailsWhatWaits(string kind, bool isWaiting)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        await session.Send("mk-hold-alpha");
        await Busy();
        Task<string> mixed = session.Request("mk-say-beta", Mixed);
        Task<IPromptSession> fork = session.Fork();
        Task move = session.Move(null);

        Task closing = Close(session, isWaiting);

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => mixed.WaitAsync(Limit));
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => fork.WaitAsync(Limit));
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => move.WaitAsync(Limit));
        await closing.WaitAsync(Limit);
        await session.DisposeAsync().AsTask().WaitAsync(Limit);
        await Until(() => recorder.IsCompleted);
        Assert.Equal([PromptSessionState.Working, PromptSessionState.Waiting], States(recorder));
        Assert.DoesNotContain(recorder.Values, output => output is PromptFailureEvent or PromptInterruptedEvent);
        IPromptSession loaded = await Load(session.Id);
        Assert.Equal(Harness.Workspace, loaded.WorkspacePath);
    }

    [Theory]
    [MemberData(nameof(Closings))]
    public async Task Closing_CancelsADirectRequestAndDropsWhatWaitsForIt(string kind, bool isWaiting)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        Task<string> held = session.Request("mk-hold-alpha");
        await Busy();
        await session.Send("mk-say-beta");

        Task closing = Close(session, isWaiting);

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => held.WaitAsync(Limit));
        await closing.WaitAsync(Limit);
        await Until(() => recorder.IsCompleted);
        Assert.Empty(Messages(recorder));
        Assert.Equal([PromptSessionState.Responding, PromptSessionState.Waiting], States(recorder));
    }

    [Theory]
    [MemberData(nameof(Closings))]
    public async Task Closing_CancelsARequestInAFork(string kind, bool isWaiting)
    {
        IPromptSession session = await Create(kind);
        Task<string> held = session.Request("mk-hold-alpha", Forked);
        await Busy();

        Task closing = Close(session, isWaiting);

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => held.WaitAsync(Limit));
        await closing.WaitAsync(Limit);
        await session.DisposeAsync().AsTask().WaitAsync(Limit);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Finish_LetsTheWorkEndAndDropsWhatItDidNotHearOf(string kind)
    {
        IPromptSession session = await Create(kind);
        session.Configuration.IsShellAllowed = true;
        session.Configuration.IsTaskFollowUpAllowed = true;
        Recorder<PromptEvent> recorder = Record(session);
        await session.Send("mk-work-alpha");
        await Busy();
        await Harness.EndTask(session);
        await Until(() => recorder.Values.OfType<PromptTaskEvent>().Any());

        Task closing = session.Finish();
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.Send("mk-say-beta"));
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.Request("mk-say-beta"));
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.Fork());
        Assert.False(closing.IsCompleted);
        Harness.Release();
        await closing.WaitAsync(Limit);

        await Until(() => recorder.IsCompleted);
        Assert.Equal(["re:mk-work-alpha"], Messages(recorder));
        Assert.Equal([PromptSessionState.Working, PromptSessionState.Waiting], States(recorder));
        IPromptSession loaded = await Load(session.Id);
        Assert.Equal(["mk-work-alpha", "re:mk-work-alpha"], await Said(loaded));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Finish_LetsWhatWasAskedBeforeEnd(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        Task<string> held = session.Request("mk-work-alpha");
        await Busy();
        await session.Send("mk-say-beta");
        Task<IPromptSession> waiting = session.Fork();

        Task closing = session.Finish();
        Harness.Release();

        Assert.Equal("re:mk-work-alpha", await held.WaitAsync(Limit));
        IPromptSession fork = Keep(await waiting.WaitAsync(Limit));
        await closing.WaitAsync(Limit);
        Assert.Equal(["re:mk-work-alpha", "re:mk-say-beta"], Messages(recorder));
        Assert.StartsWith("mk-work-alpha", string.Join(' ', await Inputs(fork)), StringComparison.Ordinal);
        await session.Finish().WaitAsync(Limit);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AFinishThatIsGivenUp_LeavesTheWorkUntilTheSessionIsDisposed(string kind)
    {
        IPromptSession session = await Create(kind);
        Task<string> held = session.Request("mk-hold-alpha");
        await Busy();
        using CancellationTokenSource cancellation = new();
        Task closing = session.Finish(cancellation.Token);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => closing.WaitAsync(Limit));

        Assert.False(held.IsCompleted);
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.Send("mk-say-beta"));
        await session.DisposeAsync().AsTask().WaitAsync(Limit);
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => held.WaitAsync(Limit));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task DisposingThePrompter_ClosesItsSessionsAndLetsItMakeNoMore(string kind)
    {
        IPromptSession working = await Create(kind);
        IPromptSession idle = Keep(await Harness.Prompter.Create(Harness.Setup));
        Task<string> held = working.Request("mk-hold-alpha");
        await Busy();

        await Harness.Prompter.DisposeAsync().AsTask().WaitAsync(Limit);
        await Harness.Prompter.DisposeAsync().AsTask().WaitAsync(Limit);

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => held.WaitAsync(Limit));
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => idle.Send("mk-say-beta"));
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => Harness.Prompter.Create(Harness.Setup));
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => Harness.Prompter.Load(idle.Id));
        Assert.Equal(2, (await Harness.Prompter.List()).Count);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task EverythingAskedOfADisposedSession_Throws(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        PromptHistoryEntry entry = (await History(session))[0];
        await session.DisposeAsync();
        await session.DisposeAsync();
        session.Dispose();

        Func<Task>[] operations =
        [
            () => session.Request("x"),
            () => session.Request("x", Mixed),
            () => session.Request("x", Forked),
            () => session.Send("x"),
            () => session.Interrupt(),
            () => session.Fork(),
            () => session.Fork(new PromptForkOptions { At = entry.Point }),
            () => session.Fork(new PromptForkOptions { SkipRunning = true }),
            () => session.Rewind(entry.Point),
            () => session.Move(null),
            () => session.Switch(Harness.Other),
            () => session.Compact(),
            () => session.GetContext(),
            () => History(session),
            () => Task.FromResult(session.GrantReadAccess(Harness.Workspace))
        ];

        foreach (Func<Task> operation in operations)
        {
            await PromptAssert.Fails(PromptFailureKind.Disposed, operation);
        }

        Assert.Equal(PromptSessionState.Waiting, session.State);
        await session.Finish();
        Recorder<PromptEvent> late = Record(session);
        await Until(() => late.IsCompleted);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Load_ContinuesTheConversationWithWhatIsStored(string kind)
    {
        IPromptSession session = await Create(kind);
        session.Configuration.Model = PromptCapability.Max;
        session.Configuration.Instructions = "Be brief.";
        session.Configuration.IsTaskFollowUpAllowed = true;
        session.Transient.Tools.Add(PromptTool.Create<Question, string>("mine", "d", (_, _) => Task.FromResult("x")));
        session.Transient.Asker = (_, _) => Task.FromResult(PromptAnswer.Choose("a"));
        session.Transient.Search = new RecordingSearch();
        session.Transient.McpServers["db"] = PromptMcpServer.Http("https://example.com/mcp");
        session.Transient.ApplicationInstructions = "Use the tools.";
        session.Transient.IsDetailReported = false;
        await Ask(session, "mk-say-alpha");

        // It is waited for while it closes.
        session.Dispose();
        IPromptSession loaded = await Load(session.Id);

        Assert.NotSame(session, loaded);
        Assert.Equal((session.Id, session.Provider, session.WorkspacePath), (loaded.Id, loaded.Provider, loaded.WorkspacePath));
        Assert.Equal((PromptCapability.Max, "Be brief.", true), (loaded.Configuration.Model.Capability, loaded.Configuration.Instructions, loaded.Configuration.IsTaskFollowUpAllowed));
        Assert.Empty(loaded.Transient.Tools);
        Assert.Empty(loaded.Transient.McpServers);
        Assert.Null(loaded.Transient.Asker);
        Assert.Null(loaded.Transient.Search);
        Assert.Equal((null, true), (loaded.Transient.ApplicationInstructions, loaded.Transient.IsDetailReported));
        Assert.Equal(new PromptUsage(), loaded.Usage);
        Assert.Null(loaded.Model);
        await Ask(loaded, "mk-say-beta");
        Assert.Equal(["mk-say-alpha", "re:mk-say-alpha", "mk-say-beta", "re:mk-say-beta"], await Said(loaded));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ASessionThatIsOpen_IsNotLoadedOrMovedAgain(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");

        await PromptAssert.Fails(PromptFailureKind.WrongState, () => Load(session.Id), "session_open");
        await PromptAssert.Fails(PromptFailureKind.WrongState, () => Harness.Prompter.Move(session.Id, Harness.Temp.Path), "session_open");
        Assert.Equal(Harness.Workspace, session.WorkspacePath);
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));

        await session.DisposeAsync();
        IPromptSession loaded = await Load(session.Id);
        await Assert.ThrowsAsync<PromptException>(() => Load(session.Id));
        await Assert.ThrowsAsync<PromptException>(() => Load("missing"));
        await Assert.ThrowsAsync<PromptException>(() => Load(Guid.NewGuid().ToString("N")));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Load_TakesTheIdentifierInAnyFormOfAGuid(string kind)
    {
        IPromptSession session = await Create(kind);
        await session.DisposeAsync();

        IPromptSession loaded = await Load(Guid.Parse(session.Id).ToString("D").ToUpperInvariant());

        Assert.Equal(session.Id, loaded.Id);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Delete_ClosesASessionThatIsOpenAndRemovesIt(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        Task<string> held = session.Request("mk-hold-alpha");
        await Busy();

        Assert.True(await Harness.Prompter.Delete(session.Id).WaitAsync(Limit));

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => held.WaitAsync(Limit));
        await Until(() => recorder.IsCompleted);
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.Send("mk-say-beta"));
        Assert.Empty(await Harness.Prompter.List());
        await Assert.ThrowsAsync<PromptException>(() => Load(session.Id));
        Assert.False(await Harness.Prompter.Delete(session.Id));
        Assert.False(await Harness.Prompter.Delete("missing"));
        Assert.True(Directory.Exists(Harness.Workspace));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AServerOfTheApplication_IsReportedOnceWhenTheAiHasItOrNot(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        (session as FakePromptSession)?.FailServer("bad", "refused");
        await Ask(session, "mk-say-alpha");
        session.Transient.McpServers["good"] = PromptMcpServer.Http("https://example.com/mcp");
        session.Transient.McpServers["bad"] = PromptMcpServer.Stdio("missing");

        await Ask(session, "mk-say-beta");
        await Ask(session, "mk-say-gamma");

        List<PromptServerEvent> states = [.. recorder.Values.OfType<PromptServerEvent>().OrderBy(state => state.Name, StringComparer.Ordinal)];
        string? work = recorder.Values.OfType<PromptMessageEvent>().Single(message => message.Text == "re:mk-say-beta").Work;
        Assert.Equal(
            [new PromptServerEvent { Name = "bad", State = PromptServerState.Failed, Error = "refused", Work = work }, new PromptServerEvent { Name = "good", State = PromptServerState.Connected, Work = work }],
            states);

        // Another server of the name is another one.
        session.Transient.McpServers["good"] = PromptMcpServer.Http("https://example.com/other");
        await Ask(session, "mk-say-delta");
        Assert.Equal(3, recorder.Values.OfType<PromptServerEvent>().Count());
        Assert.DoesNotContain(await History(session), entry => entry.Event is PromptServerEvent);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WithoutDetails_TheRestIsStillReported(string kind)
    {
        IPromptSession session = await Create(kind);
        session.Configuration.IsShellAllowed = true;
        session.Transient.IsDetailReported = false;
        Recorder<PromptEvent> recorder = Record(session);
        await Ask(session, "mk-say-alpha");

        await Harness.EndTask(session);
        await Until(() => recorder.Values.OfType<PromptTaskEvent>().Any());
        await Assert.ThrowsAsync<PromptException>(() => Ask(session, "mk-fail-beta"));

        Assert.Equal(["re:mk-say-alpha"], Messages(recorder));
        Assert.Single(recorder.Values.OfType<PromptFailureEvent>());
        Assert.DoesNotContain(recorder.Values, happened => happened.IsDetail);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Fork_HasTheConversationAndTheConfigurationAndGoesItsOwnWay(string kind)
    {
        IPromptSession session = await Create(kind);
        session.Configuration.Instructions = "origin";
        PromptTool tool = PromptTool.Create<Question, string>("mine", "d", (_, _) => Task.FromResult("x"));
        RecordingSearch search = new();
        session.Transient.Tools.Add(tool);
        session.Transient.Search = search;
        session.Transient.ApplicationInstructions = "Use the tools.";
        session.Transient.IsDetailReported = false;
        await Ask(session, "mk-say-alpha");

        IPromptSession fork = Keep(await session.Fork());
        fork.Configuration.Instructions = "fork";
        await Ask(fork, "mk-say-beta");
        await Ask(session, "mk-say-gamma");

        Assert.NotEqual(session.Id, fork.Id);
        Assert.Equal(("origin", session.WorkspacePath), (session.Configuration.Instructions, fork.WorkspacePath));
        Assert.Equal([tool], fork.Transient.Tools);
        Assert.Same(search, fork.Transient.Search);
        Assert.Equal(("Use the tools.", false), (fork.Transient.ApplicationInstructions, fork.Transient.IsDetailReported));
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(fork));
        Assert.Equal(["mk-say-alpha", "mk-say-gamma"], await Inputs(session));
        Assert.Equal(2, (await Harness.Prompter.List()).Count);
        await fork.DisposeAsync();
        IPromptSession loaded = await Load(fork.Id);
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(loaded));
        Assert.Empty(loaded.Transient.Tools);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Fork_DuringAPrompt_WaitsForItUnlessItSkipsIt(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        // What is running is told apart by time, so a small correction of the clock must not reach back to what came before.
        await Task.Delay(250);
        Task<string> held = session.Request("mk-work-beta");
        await Busy();

        Task<IPromptSession> waiting = session.Fork();
        IPromptSession finished = Keep(await session.Fork(new PromptForkOptions { SkipRunning = true }).WaitAsync(Limit));
        List<PromptHistoryEntry> history = await History(session);
        IPromptSession earlier = Keep(await session.Fork(new PromptForkOptions { At = history[^1].Point, SkipRunning = true }).WaitAsync(Limit));
        PromptHistoryEntry current = history.First(entry => entry.Text.Contains("mk-work-beta", StringComparison.Ordinal));
        await PromptAssert.Fails(PromptFailureKind.NotFound, () => session.Fork(new PromptForkOptions { At = current.Point, SkipRunning = true }).WaitAsync(Limit), "point_missing");
        Assert.Equal(["mk-say-alpha", "re:mk-say-alpha"], await Said(earlier));
        Assert.False(waiting.IsCompleted);
        Assert.Equal(["mk-say-alpha", "re:mk-say-alpha"], await Said(finished));
        Harness.Release();
        await held.WaitAsync(Limit);
        IPromptSession fork = Keep(await waiting.WaitAsync(Limit));

        Assert.Equal(["mk-say-alpha", "re:mk-say-alpha", "mk-work-beta", "re:mk-work-beta"], await Said(fork));
        await Ask(finished, "mk-say-gamma");
        Assert.Equal(["mk-say-alpha", "mk-say-gamma"], await Inputs(finished));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Fork_ThatSkipsTheFirstPrompt_HasNoConversation(string kind)
    {
        IPromptSession session = await Create(kind);
        Task<string> held = session.Request("mk-work-alpha");
        await Busy();

        IPromptSession fork = Keep(await session.Fork(new PromptForkOptions { SkipRunning = true }).WaitAsync(Limit));
        Harness.Release();
        await held.WaitAsync(Limit);

        Assert.Empty(await History(fork));
        await Ask(fork, "mk-say-beta");
        Assert.Equal(["mk-say-beta"], await Inputs(fork));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ForkAndRewind_GoToTheEndOfTheExchangeOfAnEntry(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");
        await Ask(session, "mk-say-gamma");
        List<PromptHistoryEntry> history = await History(session);

        IPromptSession fork = Keep(await session.Fork(new PromptForkOptions { At = history.Single(entry => entry.Text == "mk-say-alpha").Point }));
        await Ask(fork, "mk-say-delta");
        Assert.Equal(["mk-say-alpha", "mk-say-delta"], await Inputs(fork));

        await session.Rewind(history.Single(entry => entry.Text == "re:mk-say-beta").Point);
        await Ask(session, "mk-say-epsilon");
        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-epsilon"], await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AForkOrRewindThatHadNoPromptYet_HoldsNothingThatCameAfterIt(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");
        PromptHistoryEntry first = (await History(session))[^1];

        IPromptSession whole = Keep(await session.Fork());
        IPromptSession part = Keep(await session.Fork(new PromptForkOptions { At = first.Point }));
        await Ask(session, "mk-say-gamma");

        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(whole));
        Assert.Equal(["mk-say-alpha"], await Inputs(part));
        await Ask(whole, "mk-say-delta");
        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-delta"], await Inputs(whole));

        await session.Rewind(first.Point);
        Assert.Equal(["mk-say-alpha"], await Inputs(session));
        IPromptSession again = Keep(await session.Fork());
        await session.DisposeAsync();
        IPromptSession loaded = await Load(session.Id);
        Assert.Equal(["mk-say-alpha"], await Inputs(loaded));
        Assert.Equal(["mk-say-alpha"], await Inputs(again));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ForkAndRewind_AtAPlaceThatIsNotInTheConversation_Fail(string kind)
    {
        IPromptSession session = await Create(kind);
        await Assert.ThrowsAsync<PromptException>(() => session.Fork(new PromptForkOptions { At = new PromptHistoryPoint(0) }));
        await Assert.ThrowsAsync<PromptException>(() => session.Rewind(new PromptHistoryPoint(0)));
        await Ask(session, "mk-say-alpha");

        foreach (PromptHistoryPoint stranger in (PromptHistoryPoint[])[new(1_000_000), new(0, 0, 7)])
        {
            await Assert.ThrowsAsync<PromptException>(() => session.Fork(new PromptForkOptions { At = stranger }));
            await Assert.ThrowsAsync<PromptException>(() => session.Rewind(stranger));
        }

        Assert.Equal(["mk-say-alpha"], await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Rewind_DuringAPrompt_WaitsForIt(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        PromptHistoryEntry first = (await History(session))[0];
        Task<string> held = session.Request("mk-work-beta");
        await Busy();

        Task rewind = session.Rewind(first.Point);
        Assert.False(rewind.IsCompleted);
        Harness.Release();

        Assert.Equal("re:mk-work-beta", await held.WaitAsync(Limit));
        await rewind.WaitAsync(Limit);
        Assert.Equal(["mk-say-alpha"], await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task History_IsReadInPagesNewestFirstAndGrowsWithThePrompt(string kind)
    {
        IPromptSession session = await Create(kind);
        Assert.Empty(await History(session));
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");

        List<PromptHistoryEntry> newest = await session.GetHistory().Take(2).ToListAsync();
        Assert.Equal(["re:mk-say-beta", "mk-say-beta"], newest.Select(entry => entry.Text));
        Assert.Equal([typeof(PromptMessageEvent), typeof(PromptInputEvent)], newest.Select(entry => entry.Event.GetType()));
        List<PromptHistoryEntry> older = await session.GetHistory(newest[^1].Point).ToListAsync();
        Assert.Equal(["re:mk-say-alpha", "mk-say-alpha"], older.Select(entry => entry.Text));
        Assert.Empty(await session.GetHistory(older[^1].Point).ToListAsync());

        Task<string> held = session.Request("mk-work-gamma");
        await Busy();
        Assert.Equal(["mk-work-gamma"], await Newer(session, newest[0]));
        Harness.Release();
        await held.WaitAsync(Limit);
        Assert.Equal(["re:mk-work-gamma", "mk-work-gamma"], await Newer(session, newest[0]));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Switch_MovesTheConversationToAnotherProvider(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        session.Configuration.Model = PromptModelTarget.Named("nothing-anyone-offers", null, PromptCapability.Strong);
        session.Configuration.Effort = PromptEffortTarget.Named("nothing-anyone-offers");
        Recorder<PromptEvent> recorder = Record(session);

        await session.Switch(Harness.Other);

        Assert.Equal(PromptProvider.Codex, session.Provider);
        Assert.Equal((null, PromptCapability.Strong), (session.Configuration.Model.Name, session.Configuration.Model.Capability));
        Assert.Null(session.Configuration.Effort.Level);
        Assert.Null(session.Model);
        Assert.Empty(recorder.Values);
        await Ask(session, "mk-say-beta");
        Assert.Equal(["mk-say-alpha", "re:mk-say-alpha", "mk-say-beta", "re:mk-say-beta"], await Said(session));

        await session.DisposeAsync();
        IPromptSession loaded = await Load(session.Id);
        Assert.Equal(PromptProvider.Codex, loaded.Provider);
        Assert.Equal(PromptProvider.Codex, Assert.Single(await Harness.Prompter.List()).Provider);
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(loaded));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Switch_ToAnotherAccount_TakesTheConversationAlongAndCanGoBack(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");

        await session.Switch(Harness.OtherAccount);
        await Ask(session, "mk-say-beta");
        PromptHistoryEntry first = (await History(session))[^1];
        await session.Switch(Harness.Setup);
        await Ask(session, "mk-say-gamma");

        Assert.Equal(PromptProvider.Claude, session.Provider);
        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-gamma"], await Inputs(session));
        Assert.Equal([2, 1, 0], (await History(session)).Where(entry => entry.Event is PromptInputEvent).Select(entry => entry.Point.Part).Distinct());
        await session.Rewind(first.Point);
        Assert.Equal(["mk-say-alpha"], await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ForkAndRewind_PastASwitch_GoBackToTheEarlierProvider(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        PromptHistoryEntry first = (await History(session))[0];
        await session.Switch(Harness.Other);
        await Ask(session, "mk-say-beta");

        IPromptSession fork = Keep(await session.Fork(new PromptForkOptions { At = first.Point }));
        await session.Rewind(first.Point);

        Assert.Equal((PromptProvider.Claude, PromptProvider.Claude), (fork.Provider, session.Provider));
        await Ask(session, "mk-say-gamma");
        Assert.Equal(["mk-say-alpha", "mk-say-gamma"], await Inputs(session));
        Assert.Equal(["mk-say-alpha"], await Inputs(fork));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Switch_ToTheSameProvider_KeepsTheModelAndTheConversation(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        PromptRunning? before = session.Model;

        await session.Switch(Harness.Setup);

        Assert.NotNull(before);
        Assert.Equal(before, session.Model);
        await Ask(session, "mk-say-beta");
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(session));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => session.Switch(new LocalSetup()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => session.Switch(null!));
        Assert.Equal(PromptProvider.Claude, session.Provider);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Move_KeepsTheConversationInAnotherFolder(string kind)
    {
        IPromptSession session = await Create(kind);
        string folder = Directory.CreateDirectory(Harness.Temp.Combine("other")).FullName;
        await Ask(session, "mk-say-alpha");
        Task<string> held = session.Request("mk-work-beta");
        await Busy();

        await PromptAssert.Fails(PromptFailureKind.WorkspaceMissing, () => session.Move(Harness.Temp.Combine("missing")));
        Task move = session.Move(folder);
        Assert.False(move.IsCompleted);
        Harness.Release();
        await held.WaitAsync(Limit);
        await move.WaitAsync(Limit);

        Assert.Equal(folder, session.WorkspacePath);
        Assert.Equal(["mk-say-alpha", "mk-work-beta"], await Inputs(session));
        await session.Move(null);
        Assert.DoesNotContain(session.WorkspacePath, (string[])[folder, Harness.Workspace]);
        Assert.Contains(session.Id, session.WorkspacePath, StringComparison.Ordinal);
        IPromptSession fork = Keep(await session.Fork());
        Assert.Contains(fork.Id, fork.WorkspacePath, StringComparison.Ordinal);
        await Ask(session, "mk-say-gamma");
        Assert.Equal(["mk-say-alpha", "mk-work-beta", "mk-say-gamma"], await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Fork_IntoAWorkspace_WorksThereAndLeavesTheSessionWhereItIs(string kind)
    {
        IPromptSession session = await Create(kind);
        string folder = Directory.CreateDirectory(Harness.Temp.Combine("other")).FullName;
        await Ask(session, "mk-say-alpha");
        await PromptAssert.Fails(PromptFailureKind.WorkspaceMissing, () => session.Fork(new PromptForkOptions { WorkspacePath = Harness.Temp.Combine("missing") }));
        Assert.Single(await Harness.Prompter.List());

        IPromptSession fork = Keep(await session.Fork(new PromptForkOptions { WorkspacePath = folder }).WaitAsync(Limit));

        Assert.Equal((folder, Harness.Workspace), (fork.WorkspacePath, session.WorkspacePath));
        await Ask(fork, "mk-say-beta");
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(fork));
        Assert.Equal(["mk-say-alpha"], await Inputs(session));
        await fork.DisposeAsync();
        Assert.Equal(folder, (await Load(fork.Id)).WorkspacePath);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ThePrompterMovesASessionThatIsClosedBackToAFolderTheLibraryMakes(string kind)
    {
        IPromptSession session = await Create(kind);
        string folder = Directory.CreateDirectory(Harness.Temp.Combine("other")).FullName;
        await Ask(session, "mk-say-alpha");
        await session.DisposeAsync();

        await Harness.Prompter.Move(session.Id, null);

        Assert.Null((await Harness.Prompter.Read(session.Id)).Setup!.WorkspacePath);
        IPromptSession loaded = await Load(session.Id);
        string made = loaded.WorkspacePath;
        Assert.Contains(session.Id, made, StringComparison.Ordinal);
        Assert.True(Directory.Exists(Harness.Workspace));
        await Ask(loaded, "mk-say-beta");
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(loaded));
        IPromptSession fork = Keep(await loaded.Fork());
        Assert.Contains(fork.Id, fork.WorkspacePath, StringComparison.Ordinal);
        await loaded.DisposeAsync();
        await Harness.Prompter.Move(session.Id, null);
        Assert.Equal(made, (await Harness.Prompter.List()).Single(info => info.Id == session.Id).WorkspacePath);
        await Harness.Prompter.Move(session.Id, folder);
        Assert.Equal(folder, (await Load(session.Id)).WorkspacePath);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ThePrompterMovesASessionThatIsClosed(string kind)
    {
        IPromptSession session = await Create(kind);
        string folder = Directory.CreateDirectory(Harness.Temp.Combine("other")).FullName;
        await Ask(session, "mk-say-alpha");
        await session.DisposeAsync();
        DateTimeOffset before = Assert.Single(await Harness.Prompter.List()).LastLoaded;

        await PromptAssert.Fails(PromptFailureKind.WorkspaceMissing, () => Harness.Prompter.Move(session.Id, Harness.Temp.Combine("missing")));
        await Assert.ThrowsAsync<PromptException>(() => Harness.Prompter.Move(Guid.NewGuid().ToString("N"), folder));
        await Harness.Prompter.Move(session.Id, folder);

        PromptSessionInfo listed = Assert.Single(await Harness.Prompter.List());
        Assert.Equal((folder, before), (listed.WorkspacePath, listed.LastLoaded));
        IPromptSession loaded = await Load(session.Id);
        Assert.Equal(folder, loaded.WorkspacePath);
        Assert.Equal(["mk-say-alpha"], await Inputs(loaded));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task LoadOrCreate_MakesASessionOnlyWhenThereIsNone(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        await PromptAssert.Fails(PromptFailureKind.WrongState, () => Open(session.Id, Harness.Setup), "session_open");
        await session.DisposeAsync();

        PromptOpened opened = await Open(session.Id, Harness.Setup, new PromptSessionOptions { Instructions = "Be brief." });

        Assert.Equal((session.Id, false, false, false), (opened.Session.Id, opened.IsNew, opened.IsMoved, opened.IsSwitched));
        Assert.Equal("Be brief.", opened.Session.Configuration.Instructions);
        Assert.Equal(["mk-say-alpha"], await Inputs(opened.Session));

        foreach (string? gone in (string?[])[null, "missing", Guid.NewGuid().ToString("N")])
        {
            PromptOpened made = await Open(gone, Harness.Setup, new PromptSessionOptions { Instructions = "New." });
            Assert.Equal((true, false, false), (made.IsNew, made.IsMoved, made.IsSwitched));
            Assert.Equal(("New.", Harness.Workspace), (made.Session.Configuration.Instructions, made.Session.WorkspacePath));
            Assert.NotEqual(gone, made.Session.Id);
        }

        Assert.Equal(4, (await Harness.Prompter.List()).Count);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task LoadOrCreate_WithAnotherWorkspaceAndProvider_TakesTheConversationThere(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        await session.DisposeAsync();
        Directory.Move(Harness.Workspace, Harness.Temp.Combine("renamed"));
        PromptSetup setup = Harness.Other with { WorkspacePath = Harness.Temp.Combine("renamed") };
        PromptSessionOptions options = new() { Model = PromptModelTarget.Named("its-own-model"), Instructions = "Be brief." };

        PromptOpened opened = await Open(session.Id, setup, options);

        Assert.Equal((session.Id, false, true, true), (opened.Session.Id, opened.IsNew, opened.IsMoved, opened.IsSwitched));
        Assert.Equal((PromptProvider.Codex, Harness.Temp.Combine("renamed")), (opened.Session.Provider, opened.Session.WorkspacePath));
        Assert.Equal(("its-own-model", "Be brief."), (opened.Session.Configuration.Model.Name, opened.Session.Configuration.Instructions));
        await Ask(opened.Session, "mk-say-beta");
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(opened.Session));
        await opened.Session.DisposeAsync();

        PromptOpened again = await Open(session.Id, setup);

        Assert.Equal((false, false, false), (again.IsNew, again.IsMoved, again.IsSwitched));
        Assert.Equal("its-own-model", again.Session.Configuration.Model.Name);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task LoadOrCreate_WorksWhenTheStoredSetupNoLongerDoes(string kind)
    {
        await Create(kind);
        PromptSetup setup = new ClaudeSetup { WorkspacePath = Harness.Workspace };
        PromptEnvironment before = Harness.Prompter.Environment;
        Harness.Prompter.Reconfigure(before with { ClaudeApiKey = "key" });
        IPromptSession session = Keep(await Harness.Prompter.Create(setup));
        await Ask(session, "mk-say-alpha");
        await session.DisposeAsync();
        Harness.Prompter.Reconfigure(before);
        await PromptAssert.Fails(PromptFailureKind.Authentication, () => Load(session.Id), "missing_environment");

        PromptOpened opened = await Open(session.Id, setup);

        Assert.Equal((session.Id, false, false, true), (opened.Session.Id, opened.IsNew, opened.IsMoved, opened.IsSwitched));
        await Ask(opened.Session, "mk-say-beta");
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(opened.Session));
        await opened.Session.DisposeAsync();
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], await Inputs(await Load(session.Id)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task LoadOrCreate_WithWhatCannotBeUsed_ChangesAndMakesNothing(string kind)
    {
        IPromptSession session = await Create(kind, new PromptSessionOptions { IsShellAllowed = true });
        await Ask(session, "mk-say-alpha");
        await session.DisposeAsync();
        PromptSessionInfo before = Assert.Single(await Harness.Prompter.List());
        string folder = Directory.CreateDirectory(Harness.Temp.Combine("other")).FullName;

        foreach (string? id in (string?[])[session.Id, null])
        {
            await Assert.ThrowsAsync<ArgumentNullException>(() => Open(id, null!));
            await PromptAssert.Fails(PromptFailureKind.Configuration, () => Open(id, new LocalSetup { WorkspacePath = folder }), "invalid_setup");
            await PromptAssert.Fails(PromptFailureKind.Authentication, () => Open(id, new ClaudeSetup { WorkspacePath = folder, Account = Harness.Temp.Combine("nobody") }), "missing_account");
            await PromptAssert.Fails(PromptFailureKind.WorkspaceMissing, () => Open(id, Harness.Other with { WorkspacePath = Harness.Temp.Combine("missing") }));
            await Assert.ThrowsAnyAsync<ArgumentException>(() => Open(id, Harness.Other with { WorkspacePath = folder }, new PromptSessionOptions { IdleRelease = TimeSpan.Zero }));
            await PromptAssert.Fails(PromptFailureKind.Configuration, () => Open(id, Harness.Other with { WorkspacePath = folder }, new PromptSessionOptions { IsShellAllowed = true, IsWorkspaceWriteAllowed = false }), "shell_writes");
        }

        Assert.Equal(before, Assert.Single(await Harness.Prompter.List()));
        Assert.Equal(["mk-say-alpha"], await Inputs(await Load(session.Id)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Labels_AreListedAndStoredAndReplacedAsAWhole(string kind)
    {
        Dictionary<string, string> labels = new() { ["Project"] = "portal", ["user"] = "7" };
        IPromptSession session = await Create(kind, new PromptSessionOptions { Labels = labels });
        IPromptSession plain = Keep(await Harness.Prompter.Create(Harness.Setup));
        labels["user"] = "changed by the caller";

        Assert.Equal("7", session.Configuration.Labels["user"]);
        Assert.Empty(plain.Configuration.Labels);
        Assert.Equal(session.Id, Assert.Single(await Harness.Prompter.List(), info => info.Labels.GetValueOrDefault("Project") == "portal").Id);
        IPromptSession fork = Keep(await session.Fork());
        Assert.Equal("portal", fork.Configuration.Labels["Project"]);

        foreach (Dictionary<string, string> wrong in (Dictionary<string, string>[])[new() { [" "] = "x" }, new() { ["x"] = null! }])
        {
            Assert.ThrowsAny<ArgumentException>(() => session.Configuration.Labels = wrong);
            Assert.ThrowsAny<ArgumentException>(() => session.Apply(new PromptSessionOptions { Labels = wrong }));
            await Assert.ThrowsAnyAsync<ArgumentException>(() => Harness.Prompter.Create(Harness.Setup, new PromptSessionOptions { Labels = wrong }));
        }

        Assert.Throws<ArgumentNullException>(() => session.Configuration.Labels = null!);
        session.Configuration.Labels = new Dictionary<string, string> { ["user"] = "8" };
        session.Apply(new PromptSessionOptions { Instructions = "Be brief." });
        await session.DisposeAsync();
        IPromptSession loaded = await Load(session.Id);
        Assert.Equal(KeyValuePair.Create("user", "8"), Assert.Single(loaded.Configuration.Labels));
        loaded.Apply(new PromptSessionOptions { Labels = new Dictionary<string, string>() });
        await loaded.DisposeAsync();
        Assert.Empty((await Harness.Prompter.List()).Single(info => info.Id == session.Id).Labels);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Read_GivesWhatIsStoredAndLeavesTheSessionAlone(string kind)
    {
        ManualTime time = new();
        PromptTool tool = PromptTool.Create<Question, string>("mine", "d", (_, _) => Task.FromResult("x"));
        PromptSessionOptions options = new() { Model = PromptModelTarget.Named("opus"), Effort = PromptEffort.Low, Instructions = "Be brief.", IsWebAllowed = true, IsWorkspaceWriteAllowed = false, Labels = new Dictionary<string, string> { ["user"] = "7" }, IdleRelease = TimeSpan.FromMinutes(5), Tools = [tool] };
        IPromptSession session = await Create(kind, options, time);
        PromptSessionInfo listed = Assert.Single(await Harness.Prompter.List());
        Assert.Equal(listed, (await Harness.Prompter.Read(session.Id)).Info);
        await session.DisposeAsync();
        time.Advance(TimeSpan.FromDays(1));

        PromptSessionDetails read = await Harness.Prompter.Read(session.Id);

        Assert.Equal(listed, read.Info);
        Assert.Equal(Harness.Setup, read.Setup);
        Assert.DoesNotContain("key", read.ToString().Split("ApiKey = ")[1].Split(',')[0], StringComparison.Ordinal);
        Assert.Equal((options.Model, options.Effort, "Be brief.", true, false, false), (read.Options.Model, read.Options.Effort, read.Options.Instructions, read.Options.IsWebAllowed, read.Options.IsWorkspaceWriteAllowed, read.Options.IsShellAllowed));
        Assert.Equal(("7", TimeSpan.FromMinutes(5)), (read.Options.Labels!["user"], read.Options.IdleRelease));
        Assert.Null(read.Options.Tools);
        Assert.Equal(listed, Assert.Single(await Harness.Prompter.List()));
        IPromptSession copy = Keep(await Harness.Prompter.Create(read.Setup!, read.Options));
        Assert.Equal(("Be brief.", "7", Harness.Workspace), (copy.Configuration.Instructions, copy.Configuration.Labels["user"], copy.WorkspacePath));
        await PromptAssert.Fails(PromptFailureKind.NotFound, () => Harness.Prompter.Read("missing"), "session_missing");
        await PromptAssert.Fails(PromptFailureKind.NotFound, () => Harness.Prompter.Read(Guid.NewGuid().ToString("N")), "session_missing");
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task StatusIntervalAndReceiptConfirmation_AreStoredCopiedToABranchAndRefuseBadValues(string kind)
    {
        IPromptSession session = await Create(kind);
        Assert.Equal((null, false), (session.Configuration.StatusInterval, session.Configuration.IsReceiptConfirmed));

        Assert.Throws<ArgumentOutOfRangeException>(() => session.Configuration.StatusInterval = TimeSpan.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Apply(new PromptSessionOptions { StatusInterval = TimeSpan.FromSeconds(-1) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Configuration.StatusInterval = TimeSpan.FromDays(50));
        session.Apply(new PromptSessionOptions { StatusInterval = TimeSpan.FromMinutes(5), IsReceiptConfirmed = true });
        await session.Request("mk-say-alpha");
        IPromptSession branch = Keep(await session.Fork());
        string id = session.Id;
        await session.DisposeAsync();

        PromptSessionDetails read = await Harness.Prompter.Read(id);
        Assert.Equal((TimeSpan.FromMinutes(5), true), (read.Options.StatusInterval, read.Options.IsReceiptConfirmed));
        IPromptSession loaded = Keep(await Harness.Prompter.Load(id));
        Assert.Equal((TimeSpan.FromMinutes(5), true), (loaded.Configuration.StatusInterval, loaded.Configuration.IsReceiptConfirmed));
        Assert.Equal((TimeSpan.FromMinutes(5), true), (branch.Configuration.StatusInterval, branch.Configuration.IsReceiptConfirmed));
        loaded.Apply(new PromptSessionOptions { StatusInterval = Timeout.InfiniteTimeSpan, IsReceiptConfirmed = false });
        Assert.Equal((null, false), (loaded.Configuration.StatusInterval, loaded.Configuration.IsReceiptConfirmed));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Prune_RemovesWhatWasNotUsedForTheTimeAndIsNotOpen(string kind)
    {
        ManualTime time = new();
        IPromptSession open = await Create(kind, null, time);
        IPromptSession prompted = Keep(await Harness.Prompter.Create(Harness.Setup));
        IPromptSession kept = Keep(await Harness.Prompter.Create(Harness.Setup, new PromptSessionOptions { Labels = new Dictionary<string, string> { ["keep"] = "yes" } }));
        IPromptSession unused = Keep(await Harness.Prompter.Create(Harness.Setup));
        await kept.DisposeAsync();
        await unused.DisposeAsync();
        time.Advance(TimeSpan.FromDays(30));
        await Ask(prompted, "mk-say-alpha");
        await prompted.DisposeAsync();
        time.Advance(TimeSpan.FromDays(10));
        List<string> asked = [];

        IReadOnlyList<PromptSessionInfo> pruned = await Harness.Prompter.Prune(TimeSpan.FromDays(20), info =>
        {
            asked.Add(info.Id);
            return !info.Labels.ContainsKey("keep");
        });

        Assert.Equal(unused.Id, Assert.Single(pruned).Id);
        Assert.DoesNotContain(prompted.Id, asked);
        List<string> left = [.. (await Harness.Prompter.List()).Select(info => info.Id)];
        Assert.Equal(new[] { open.Id, prompted.Id, kept.Id }.Order(), left.Order());
        PromptSessionInfo used = (await Harness.Prompter.List()).Single(info => info.Id == prompted.Id);
        Assert.Equal((TimeSpan.FromDays(40), TimeSpan.FromDays(10)), (time.GetUtcNow() - used.LastLoaded, time.GetUtcNow() - used.LastUsed));

        Assert.Equal(new[] { prompted.Id, kept.Id }.Order(), (await Harness.Prompter.Prune(TimeSpan.Zero)).Select(info => info.Id).Order());
        Assert.Equal("re:mk-say-beta", await Ask(open, "mk-say-beta"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Harness.Prompter.Prune(TimeSpan.FromDays(-1)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task IdleRelease_EndsTheProcessAndTheSessionGoesOnAsBefore(string kind)
    {
        PromptTool tool = PromptTool.Create<Question, string>("mine", "d", (_, _) => Task.FromResult("x"));
        IPromptSession session = await Create(kind, new PromptSessionOptions { IdleRelease = TimeSpan.FromMilliseconds(200), Tools = [tool] });
        Recorder<PromptEvent> recorder = Record(session);
        await Ask(session, "mk-say-alpha");
        PromptRunning? model = session.Model;

        await Harness.Released().WaitAsync(Limit);

        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.Equal([tool], session.Transient.Tools);
        await session.GetContext().WaitAsync(Limit);
        await Harness.Released().WaitAsync(Limit);
        await session.Send("mk-say-beta");
        await Until(() => Messages(recorder).Count == 2);
        await Harness.Released().WaitAsync(Limit);
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-gamma"], await Inputs(session));
        Assert.Equal(model, session.Model);
        Assert.Equal(["re:mk-say-alpha", "re:mk-say-beta", "re:mk-say-gamma"], Messages(recorder));
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task IdleRelease_IsOffUntilItIsSetAndCanBeTurnedOff(string kind)
    {
        IPromptSession session = await Create(kind);
        Assert.Null(session.Configuration.IdleRelease);

        foreach (TimeSpan wrong in (TimeSpan[])[TimeSpan.Zero, TimeSpan.FromSeconds(-1), TimeSpan.MaxValue])
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => session.Configuration.IdleRelease = wrong);
            Assert.Throws<ArgumentOutOfRangeException>(() => session.Apply(new PromptSessionOptions { IdleRelease = wrong }));
        }

        session.Configuration.IdleRelease = TimeSpan.FromHours(1);
        session.Apply(new PromptSessionOptions { Instructions = "Be brief." });
        await session.DisposeAsync();
        IPromptSession loaded = await Load(session.Id);
        Assert.Equal(TimeSpan.FromHours(1), loaded.Configuration.IdleRelease);
        loaded.Apply(new PromptSessionOptions { IdleRelease = Timeout.InfiniteTimeSpan });
        Assert.Null(loaded.Configuration.IdleRelease);
        await loaded.DisposeAsync();
        Assert.Null((await Load(session.Id)).Configuration.IdleRelease);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task TheEndOfATask_IsReportedAndStartsWorkOnlyWhenAllowed(string kind)
    {
        IPromptSession session = await Create(kind);
        session.Configuration.IsShellAllowed = true;
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = Record(session);

        await Harness.EndTask(session);
        await Until(() => recorder.Values.OfType<PromptTaskEvent>().Count() == 1);
        Assert.Empty(States(recorder));

        // What was not heard of is told together with what ends next.
        session.Configuration.IsTaskFollowUpAllowed = true;
        await Harness.EndTask(session);
        await Until(() => States(recorder).Count == 2);

        Assert.Equal([PromptSessionState.Working, PromptSessionState.Waiting], States(recorder));
        Assert.Equal(["re:mk-done-task"], Messages(recorder));
        string told = (await Texts(session))[0];
        Assert.Contains("The user did not type it", told, StringComparison.Ordinal);
        Assert.Contains("task-1 (echo mk-done-task) ended with exit code 0", told, StringComparison.Ordinal);
        Assert.Contains("task-2 (echo mk-done-task) ended with exit code 0", told, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task TheEndOfATask_DuringARequest_StartsWorkAfterIt(string kind)
    {
        IPromptSession session = await Create(kind);
        session.Configuration.IsShellAllowed = true;
        session.Configuration.IsTaskFollowUpAllowed = true;
        Recorder<PromptEvent> recorder = Record(session);
        Task<string> held = session.Request("mk-work-alpha");
        await Busy();

        await Harness.EndTask(session);
        await Until(() => recorder.Values.OfType<PromptTaskEvent>().Any());
        Harness.Release();

        Assert.Equal("re:mk-work-alpha", await held.WaitAsync(Limit));
        await Until(() => States(recorder).Count == 4);
        Assert.Equal([PromptSessionState.Responding, PromptSessionState.Waiting, PromptSessionState.Working, PromptSessionState.Waiting], States(recorder));
        Assert.Equal(["re:mk-work-alpha", "re:mk-done-task"], Messages(recorder));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task TheEndOfATask_BeforeAnInterrupt_StartsNothing(string kind)
    {
        IPromptSession session = await Create(kind);
        session.Configuration.IsShellAllowed = true;
        session.Configuration.IsTaskFollowUpAllowed = true;
        Recorder<PromptEvent> recorder = Record(session);
        Task<string> held = session.Request("mk-hold-alpha");
        await Busy();
        await Harness.EndTask(session);
        await Until(() => recorder.Values.OfType<PromptTaskEvent>().Any());

        Assert.True(await session.Interrupt());
        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => held.WaitAsync(Limit));
        await Ask(session, "mk-say-beta");

        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], await Inputs(session));
        Assert.Equal(PromptSessionState.Waiting, session.State);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Compact_LeavesTheStateAloneAndTheConversationGoesOn(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = Record(session);

        await session.Compact().WaitAsync(Limit);

        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
        await Until(() => States(recorder).Count == 2);
        Assert.Equal([PromptSessionState.Responding, PromptSessionState.Waiting], States(recorder));
        Assert.Contains("mk-say-beta", await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task TheOptions_StartASessionAndAreStoredAndCanBeChangedWhenItIsLoaded(string kind)
    {
        PromptTool tool = PromptTool.Create<Word, string>("echo", "Echoes.", (input, _) => Task.FromResult(input.Text));
        PromptHelper helper = new() { Name = "other", Description = "Another provider", Setup = new CodexSetup { ApiKey = "key" } };
        IPromptSession session = await Create(kind, new PromptSessionOptions { Model = PromptModelTarget.Named("opus"), Effort = PromptEffort.Low, Instructions = "Be brief.", IsSystemAccessAllowed = true, IsWorkspaceWriteAllowed = false, IsTaskFollowUpAllowed = true, Delegation = PromptDelegation.ChoicesOnly, Helpers = [helper], Tools = [tool] });

        Assert.Equal((PromptModelTarget.Named("opus"), PromptEffortTarget.At(PromptEffort.Low), "Be brief."), (session.Configuration.Model, session.Configuration.Effort, session.Configuration.Instructions));
        Assert.Equal((true, false, true, false, false, false), Switches(session));
        Assert.Equal((PromptDelegation.ChoicesOnly, helper, tool), (session.Configuration.Delegation, Assert.Single(session.Configuration.Helpers), Assert.Single(session.Transient.Tools)));
        await session.DisposeAsync();

        IPromptSession loaded = await Load(session.Id, new PromptSessionOptions { Instructions = string.Empty, IsWebAllowed = true });

        Assert.Equal((PromptModelTarget.Named("opus"), PromptEffortTarget.At(PromptEffort.Low), null), (loaded.Configuration.Model, loaded.Configuration.Effort, loaded.Configuration.Instructions));
        Assert.Equal((true, false, true, false, true, false), Switches(loaded));
        Assert.Empty(loaded.Transient.Tools);
        await loaded.DisposeAsync();

        Assert.Equal((true, false, true, false, true, false), Switches(await Load(session.Id)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task OptionsThatAreNotAllowed_MakeAndChangeNothing(string kind)
    {
        PromptTool tool = PromptTool.Create<Word, string>("echo", "Echoes.", (input, _) => Task.FromResult(input.Text));
        PromptSessionOptions wrong = new() { Instructions = "changed", Tools = [tool, tool] };
        PromptSessionOptions conflict = new() { Instructions = "changed", IsWorkspaceWriteAllowed = false, IsShellAllowed = true };
        IPromptSession session = await Create(kind, new PromptSessionOptions { Instructions = "kept" });

        Assert.ThrowsAny<ArgumentException>(() => session.Apply(wrong));
        PromptAssert.Refuses(PromptFailureKind.Configuration, () => session.Apply(conflict), "shell_writes");
        Assert.Throws<ArgumentNullException>(() => session.Apply(null!));
        Assert.Equal("kept", session.Configuration.Instructions);
        Assert.Empty(session.Transient.Tools);
        session.Apply(new PromptSessionOptions { Instructions = "applied", IsShellAllowed = true, Tools = [tool] });
        Assert.Equal(("applied", true, tool), (session.Configuration.Instructions, session.Configuration.IsShellAllowed, Assert.Single(session.Transient.Tools)));
        await session.DisposeAsync();

        await Assert.ThrowsAnyAsync<ArgumentException>(() => Harness.Prompter.Create(Harness.Setup, wrong));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Harness.Prompter.Create(Harness.Setup, conflict), "shell_writes");
        await Assert.ThrowsAnyAsync<ArgumentException>(() => Harness.Prompter.Load(session.Id, wrong));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Harness.Prompter.Load(session.Id, new PromptSessionOptions { IsWorkspaceWriteAllowed = false }), "shell_writes");
        Assert.Single(await Harness.Prompter.List());
        Assert.Equal("applied", (await Load(session.Id)).Configuration.Instructions);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ASessionWhoseWorkspaceIsNotToBeChanged_ReadsItOnlyAsDoItsBranches(string kind)
    {
        IPromptSession session = await Create(kind, new PromptSessionOptions { IsWorkspaceWriteAllowed = false });
        await session.Workspace.ListFiles(string.Empty).ToListAsync();
        await Ask(session, "mk-say-alpha");
        IPromptSession branch = Keep(await session.Fork());

        foreach (IPromptSession reading in (IPromptSession[])[session, branch])
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reading.Workspace.WriteText("note.txt", "changed"));
            PromptAssert.Refuses(PromptFailureKind.Configuration, () => reading.Configuration.IsShellAllowed = true, "shell_writes");
            Assert.False(reading.Configuration.IsWorkspaceWriteAllowed);
        }

        session.Configuration.IsWorkspaceWriteAllowed = true;
        await session.Workspace.WriteText("note.txt", "written");
        session.Configuration.IsShellAllowed = true;
        PromptAssert.Refuses(PromptFailureKind.Configuration, () => session.Configuration.IsWorkspaceWriteAllowed = false, "shell_writes");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => branch.Workspace.Delete("note.txt"));

        Assert.Equal("written", await session.Workspace.ReadText("note.txt"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task GrantReadAccess_TakesOnlyAFolderThatIsThere(string kind)
    {
        IPromptSession session = await Create(kind);

        PromptAssert.Refuses(PromptFailureKind.NotFound, () => session.GrantReadAccess(Harness.Temp.Combine("missing")));
        Assert.Throws<ArgumentException>(() => session.GrantReadAccess(" "));
        session.GrantReadAccess(Harness.Temp.Path).Dispose();
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ATypedRequest_TakesItsInputAsJson(string kind)
    {
        IPromptSession session = await Create(kind);

        Assert.Equal(new Word("mk-json-alpha"), await session.Request<Details, Word>(new Details("mk-json-alpha")).WaitAsync(Limit));

        Assert.Contains("""{"note":"mk-json-alpha"}""", (await History(session)).Select(entry => entry.Text));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ATokenCancelledBefore_KeepsTheInputFromTheAi(string kind)
    {
        IPromptSession session = await Create(kind);
        CancellationToken cancelled = new(true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Request("mk-say-alpha", cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Send("mk-say-beta", cancelled));

        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.DoesNotContain("mk-say", Harness.Told(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AllowedValues_HoldTheAnswerToThem(string kind)
    {
        IPromptSession session = await Create(kind);
        PromptRequestOptions Allow(string path, string value)
            => new() { AllowedValues = new Dictionary<string, IReadOnlyList<string>> { [path] = [value] } };

        Assert.Equal(new Word("mk-json-alpha"), await session.Request<Word>("mk-json-alpha", Allow("word", "mk-json-alpha")).WaitAsync(Limit));
        await PromptAssert.Fails(PromptFailureKind.InvalidOutput, () => session.Request<Word>("mk-json-beta", Allow("word", "other")).WaitAsync(Limit));
        await Assert.ThrowsAsync<ArgumentException>(() => session.Request<Word>("mk-json-gamma", Allow("words", "other")));
        await Assert.ThrowsAsync<ArgumentException>(() => session.Request("mk-say-gamma", Allow("word", "other")));
        Assert.Equal(PromptSessionState.Waiting, session.State);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Start_GivesTheEventsAndTheEndOfItsWork(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);

        IPromptWork work = session.Start("mk-work-alpha");
        Assert.Equal(PromptSessionState.Responding, session.State);
        Harness.Release();
        PromptResult result = await work.Result.WaitAsync(Limit);

        Assert.Equal((PromptEnd.Answered, "re:mk-work-alpha", "re:mk-work-alpha", null), (result.End, result.Text, result.LastMessage, result.Failure));
        Assert.Equal(PromptSessionState.Waiting, session.State);
        List<PromptEvent> events = await work.Events().ToListAsync().AsTask().WaitAsync(Limit);
        Assert.All(events, happened => Assert.Equal(work.Id, happened.Work));
        Assert.Equal(["re:mk-work-alpha"], events.OfType<PromptMessageEvent>().Select(message => message.Text));
        await recorder.Until(values => values.OfType<PromptStateEvent>().Count() == 2);
        Assert.Equal(events, recorder.Values.Where(happened => happened.Work == work.Id));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Start_TellsOfAFailureAndAnInterruptInTheResult(string kind)
    {
        IPromptSession session = await Create(kind);

        IPromptWork failed = session.Start("mk-fail-alpha");
        PromptResult failure = await failed.Result.WaitAsync(Limit);
        IPromptWork held = session.Start("mk-hold-beta");
        await Busy();
        PromptAssert.Refuses(PromptFailureKind.WrongState, () => session.Start("mk-say-gamma"), "session_busy");
        Assert.Throws<ArgumentException>(() => session.Start("mk-say-gamma", new PromptRequestOptions { Notes = [" "] }));
        Assert.True(await session.Interrupt());
        PromptResult interrupted = await held.Result.WaitAsync(Limit);

        Assert.Equal(PromptEnd.Failed, failure.End);
        Assert.Contains("the model failed", failure.Failure!.Message, StringComparison.Ordinal);
        Assert.Contains(await failed.Events().ToListAsync(), happened => happened is PromptFailureEvent);
        Assert.Equal((PromptEnd.Interrupted, PromptFailureKind.Interrupted), (interrupted.End, interrupted.Failure!.Kind));
        Assert.Contains(await held.Events().ToListAsync(), happened => happened is PromptInterruptedEvent);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Start_CanBeCancelledAndWorksInAForkAndMixed(string kind)
    {
        IPromptSession session = await Create(kind);
        IPromptWork held = session.Start("mk-hold-alpha");
        await Busy();
        held.Cancel();
        PromptResult cancelled = await held.Result.WaitAsync(Limit);
        Harness.Reset();
        IPromptWork mixed = session.Start("mk-work-beta", Mixed);
        await Harness.Answer("mk-work-beta", "mixed");
        (PromptEnd End, string Text) answered = await Ended(mixed);
        await Until(() => session.State == PromptSessionState.Waiting);
        IPromptWork forked = session.Start("mk-say-gamma", Forked);

        Assert.Equal(PromptEnd.Interrupted, cancelled.End);
        Assert.Equal((PromptEnd.Answered, "mixed"), answered);
        Assert.Equal((PromptEnd.Answered, "re:mk-say-gamma"), await Ended(forked));
        List<PromptEvent> events = await forked.Events().ToListAsync();
        Assert.Contains(events, happened => happened is PromptMessageEvent);
        Assert.All(events, happened => Assert.Equal(forked.Id, happened.Work));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task QueuedRequests_RunInOrderAndOneThatIsCancelledIsTakenOut(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        IPromptWork first = session.Start("mk-work-alpha", Queued);
        Assert.Equal(PromptSessionState.Responding, session.State);
        await Busy();

        IPromptWork second = session.Start("mk-say-beta", Queued with { Notes = ["mk-note-second"] });
        IPromptWork dropped = session.Start("mk-say-gamma", Queued with { Notes = ["mk-note-dropped"] });
        await session.Send("mk-say-delta", new PromptSendOptions { Notes = ["mk-note-sent"] });
        Task<Word> last = session.Request<Word>("mk-json-epsilon", Queued);
        dropped.Cancel();
        Assert.Equal(PromptEnd.Interrupted, (await dropped.Result.WaitAsync(Limit)).End);
        Assert.False(second.Result.IsCompleted);
        Harness.Release();

        Assert.Equal((PromptEnd.Answered, "re:mk-work-alpha"), await Ended(first));
        Assert.Equal((PromptEnd.Answered, "re:mk-say-beta"), await Ended(second));
        Assert.Equal(new Word("mk-json-epsilon"), await last.WaitAsync(Limit));
        await Until(() => session.State == PromptSessionState.Waiting);
        Assert.Equal(["mk-work-alpha", "mk-say-beta", "mk-say-delta", "mk-json-epsilon"], (await Inputs(session)).Distinct());
        Assert.Equal((1, 0, 1), (Told("mk-note-second"), Told("mk-note-dropped"), Told("mk-note-sent")));
        Assert.Equal(
            [PromptSessionState.Responding, PromptSessionState.Waiting, PromptSessionState.Responding, PromptSessionState.Waiting, PromptSessionState.Working, PromptSessionState.Responding, PromptSessionState.Waiting],
            States(recorder));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AQueuedRequest_WaitsForWorkAndOutlivesItsInterrupt(string kind)
    {
        IPromptSession session = await Create(kind);
        await session.Send("mk-hold-alpha");
        await Busy();
        IPromptWork waiting = session.Start("mk-say-beta", Queued);

        Assert.True(await session.Interrupt());

        Assert.Equal((PromptEnd.Answered, "re:mk-say-beta"), await Ended(waiting));
        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], await Inputs(session));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AQueuedRequest_IsFinishedByFinishAndFailsWhenTheSessionIsClosed(string kind)
    {
        IPromptSession session = await Create(kind);
        IPromptWork first = session.Start("mk-work-alpha");
        await Busy();
        IPromptWork second = session.Start("mk-say-beta", Queued);
        Task finished = session.Finish();
        PromptAssert.Refuses(PromptFailureKind.Disposed, () => session.Start("mk-say-gamma", Queued));
        Harness.Release();
        await finished.WaitAsync(Limit);

        Assert.Equal((PromptEnd.Answered, "re:mk-work-alpha"), await Ended(first));
        Assert.Equal((PromptEnd.Answered, "re:mk-say-beta"), await Ended(second));

        Harness.Reset();
        IPromptSession closed = await Load(session.Id);
        IPromptWork held = closed.Start("mk-hold-delta");
        await Busy();
        IPromptWork waiting = closed.Start("mk-say-epsilon", Queued);
        await closed.DisposeAsync();

        Assert.Equal(PromptFailureKind.Disposed, (await held.Result.WaitAsync(Limit)).Failure!.Kind);
        Assert.Equal(PromptFailureKind.Disposed, (await waiting.Result.WaitAsync(Limit)).Failure!.Kind);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Stop_EndsTheWorkAndEverythingThatWaits(string kind)
    {
        IPromptSession session = await Create(kind);
        IPromptWork running = session.Start("mk-hold-alpha");
        await Busy();
        IPromptWork waiting = session.Start("mk-say-beta", Queued);
        await session.Send("mk-say-gamma");

        await session.Stop().WaitAsync(Limit);

        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.Equal(PromptEnd.Interrupted, (await running.Result.WaitAsync(Limit)).End);
        Assert.Equal(PromptEnd.Interrupted, (await waiting.Result.WaitAsync(Limit)).End);
        Assert.Equal("re:mk-say-delta", await Ask(session, "mk-say-delta"));
        Assert.Equal(["mk-hold-alpha", "mk-say-delta"], await Inputs(session));
        await session.Stop().WaitAsync(Limit);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.Stop(TimeSpan.FromSeconds(-1)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Stop_AlsoEndsWorkThatIsJustStarting(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);

        for (int attempt = 0; attempt < 5; attempt++)
        {
            await session.Send("mk-hold-alpha");
            await session.Stop().WaitAsync(Limit);
            Assert.Equal(PromptSessionState.Waiting, session.State);
        }

        Assert.Empty(Messages(recorder));
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Stop_EndsRequestsInForksAndMixedOnes(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        IPromptWork forked = session.Start("mk-hold-beta", Forked);
        await Busy();
        Harness.Reset();
        IPromptWork mixed = session.Start("mk-hold-gamma", Mixed);
        await Busy();

        await session.Stop().WaitAsync(Limit);

        Assert.Equal(PromptEnd.Interrupted, (await forked.Result.WaitAsync(Limit)).End);
        Assert.Equal(PromptEnd.Interrupted, (await mixed.Result.WaitAsync(Limit)).End);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ModelAndEffort_CanBeGivenForOnePromptAlone(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        PromptRequestOptions once = new() { Model = PromptCapability.Max, Effort = PromptEffort.Low };
        await Ask(session, "mk-say-alpha");
        PromptRunning usual = session.Model!;

        await Ask(session, "mk-say-beta", once);
        PromptRunning other = session.Model!;
        Assert.NotEqual(usual.ModelId, other.ModelId);
        Assert.Equal("low", other.Effort);
        Assert.Equal((PromptCapability.Balanced, PromptEffort.High), (session.Configuration.Model.Capability, session.Configuration.Effort.Effort));
        await Ask(session, "mk-say-gamma");
        Assert.Equal(usual, session.Model);

        await session.Send("mk-say-delta", once);
        await Until(() => recorder.Values.OfType<PromptModelEvent>().Count() >= 3 && session.State == PromptSessionState.Waiting);
        Assert.Equal(other, session.Model);
        Assert.Equal("re:mk-say-epsilon", await Ask(session, "mk-say-epsilon", Forked with { Model = PromptCapability.Fast }));
        Assert.Equal(other, session.Model);
        await Ask(session, "mk-say-zeta", Queued);
        Assert.Equal(usual, session.Model);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AModel_IsRefusedForInputThatJoinsWork(string kind)
    {
        IPromptSession session = await Create(kind);
        await Assert.ThrowsAsync<ArgumentException>(() => session.Request("mk-say-alpha", Mixed with { Model = PromptCapability.Max }));
        await session.Send("mk-hold-alpha");
        await Busy();

        await PromptAssert.Fails(PromptFailureKind.WrongState, () => session.Send("mk-say-beta", new PromptSendOptions { Effort = PromptEffort.Low }), "session_busy");

        Assert.Equal(PromptSessionState.Working, session.State);
        await session.Stop().WaitAsync(Limit);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task InputWithAModel_SentDuringARequest_IsWorkOfItsOwn(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        IPromptWork held = session.Start("mk-work-alpha");
        await Busy();
        await session.Send("mk-say-beta");
        await session.Send("mk-say-gamma", new PromptSendOptions { Model = PromptCapability.Max });
        await session.Send("mk-say-delta");
        Harness.Release();

        await held.Result.WaitAsync(Limit);
        await Until(() => session.State == PromptSessionState.Waiting && Messages(recorder).Count == 4);

        Assert.Equal(["re:mk-work-alpha", "re:mk-say-beta", "re:mk-say-gamma", "re:mk-say-delta"], Messages(recorder));
        Assert.Equal(2, recorder.Values.OfType<PromptModelEvent>().Select(change => change.Running.ModelId).TakeLast(2).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WorkThatTheEndOfTheSessionCutOff_IsToldOfAfterALoadAndCanBeContinued(string kind)
    {
        IPromptSession session = await Create(kind);
        await Ask(session, "mk-say-alpha");
        Assert.Null(session.Unfinished);
        PromptAssert.Refuses(PromptFailureKind.WrongState, () => session.Continue(), "nothing_unfinished");
        await session.Send("mk-hold-beta");
        await Busy();
        Assert.Null(session.Unfinished);
        IPromptSession fork = Keep(await session.Fork(new PromptForkOptions { SkipRunning = true }));
        Assert.Null(fork.Unfinished);
        await session.DisposeAsync();

        IPromptSession loaded = await Load(session.Id);
        Assert.Equal("mk-hold-beta", loaded.Unfinished!.Input);
        await loaded.DisposeAsync();
        loaded = await Load(session.Id);
        Assert.Equal("mk-hold-beta", loaded.Unfinished!.Input);

        Harness.Reset();
        IPromptWork going = loaded.Continue();
        await Busy();
        Assert.Null(loaded.Unfinished);
        await loaded.Send("mk-say-gamma");
        going.Cancel();
        await going.Result.WaitAsync(Limit);
        await Until(() => loaded.State == PromptSessionState.Waiting);
        await loaded.DisposeAsync();
        Assert.Null((await Load(session.Id)).Unfinished);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task PromptsOnALocalServer_RunInOrderOneAtATime(string kind)
    {
        await Create(kind);
        IPromptSession first = Keep(await Harness.Prompter.Create(Harness.Local));
        IPromptSession second = Keep(await Harness.Prompter.Create(Harness.Local));
        IPromptSession third = Keep(await Harness.Prompter.Create(Harness.Local));
        IPromptSession fourth = Keep(await Harness.Prompter.Create(Harness.Local));
        Recorder<PromptEvent> recorder = Record(third);

        IPromptWork running = first.Start("mk-work-alpha");
        await Busy();
        IPromptWork dropped = second.Start("mk-say-beta");
        IPromptWork interrupted = fourth.Start("mk-say-gamma");
        IPromptWork waiting = third.Start("mk-say-delta");
        await Until(() => recorder.Values.OfType<PromptWaitingEvent>().Any());
        PromptWaitingEvent told = Assert.Single(recorder.Values.OfType<PromptWaitingEvent>());
        Assert.Equal((2, waiting.Id), (told.Ahead, told.Work));
        dropped.Cancel();
        Assert.Equal(PromptEnd.Interrupted, (await dropped.Result.WaitAsync(Limit)).End);
        Assert.True(await fourth.Interrupt());
        Assert.Equal(PromptEnd.Interrupted, (await interrupted.Result.WaitAsync(Limit)).End);
        Assert.Equal("re:mk-say-epsilon", await Ask(Keep(await Harness.Prompter.Create(Harness.Setup)), "mk-say-epsilon"));
        Assert.False(waiting.Result.IsCompleted);
        Harness.Release();

        Assert.Equal((PromptEnd.Answered, "re:mk-work-alpha"), await Ended(running));
        Assert.Equal((PromptEnd.Answered, "re:mk-say-delta"), await Ended(waiting));
        Assert.DoesNotContain(await running.Events().ToListAsync(), happened => happened is PromptWaitingEvent);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task TheEnvironment_SaysHowManyPromptsALocalServerTakes(string kind)
    {
        await Create(kind);
        IPromptSession first = Keep(await Harness.Prompter.Create(Harness.Local));
        Harness.Prompter.Reconfigure(Harness.Prompter.Environment with { LocalPrompts = 2 });
        IPromptSession second = Keep(await Harness.Prompter.Create(Harness.Local));
        IPromptWork running = first.Start("mk-work-alpha");
        await Busy();

        Assert.Equal("re:mk-say-beta", await Ask(second, "mk-say-beta"));

        Harness.Release();
        await running.Result.WaitAsync(Limit);
        Assert.Throws<ArgumentOutOfRangeException>(() => Harness.Prompter.Environment with { LocalPrompts = 0 });
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ClosingASessionThatWaitsForALocalServer_LeavesItsPlaceToOthers(string kind)
    {
        await Create(kind);
        IPromptSession first = Keep(await Harness.Prompter.Create(Harness.Local));
        IPromptSession second = Keep(await Harness.Prompter.Create(Harness.Local));
        IPromptSession third = Keep(await Harness.Prompter.Create(Harness.Local));
        IPromptWork running = first.Start("mk-work-alpha");
        await Busy();
        IPromptWork closed = second.Start("mk-say-beta");
        IPromptWork waiting = third.Start("mk-say-gamma");

        await second.DisposeAsync().AsTask().WaitAsync(Limit);
        Assert.Equal(PromptFailureKind.Disposed, (await closed.Result.WaitAsync(Limit)).Failure!.Kind);
        await first.Stop(TimeSpan.FromMilliseconds(200)).WaitAsync(Limit);

        Assert.Equal(PromptEnd.Interrupted, (await running.Result.WaitAsync(Limit)).End);
        Assert.Equal((PromptEnd.Answered, "re:mk-say-gamma"), await Ended(waiting));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Ask_GivesTheResultAndLeavesNothing(string kind)
    {
        IPromptSession other = await Create(kind);
        await Harness.Prompter.Ask(Harness.Setup with { WorkspacePath = null }, "mk-say-first").WaitAsync(Limit);
        IReadOnlyList<string> before = Files();

        PromptResult result = await Harness.Prompter.Ask(Harness.Setup, "mk-say-alpha", new PromptAskOptions { Request = new PromptRequestOptions { Notes = ["mk-note-alpha"], Mode = PromptRequestMode.Mixed }, Session = new PromptSessionOptions { Effort = PromptEffort.Low } }).WaitAsync(Limit);
        PromptResult unplaced = await Harness.Prompter.Ask(Harness.Setup with { WorkspacePath = null }, "mk-say-beta", CancellationToken.None).WaitAsync(Limit);

        Assert.Equal((PromptEnd.Answered, "re:mk-say-alpha", "re:mk-say-alpha", null), (result.End, result.Text, result.LastMessage, result.Failure));
        Assert.Equal((PromptEnd.Answered, "re:mk-say-beta"), (unplaced.End, unplaced.Text));
        Assert.Equal(1, Told("mk-note-alpha"));
        Assert.Equal([other.Id], (await Harness.Prompter.List()).Select(info => info.Id));
        Assert.Equal(before, Files());
        Assert.True(Directory.Exists(Harness.Workspace));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnInterruptedRequest_HasWhatWasStreamedOfAnOpenMessage(string kind)
    {
        IPromptSession session = await Create(kind);
        Recorder<PromptEvent> recorder = Record(session);
        IPromptWork work = session.Start("mk-part-alpha");
        await Until(() => recorder.Values.OfType<PromptDeltaEvent>().Count() == 2);

        await session.Interrupt();

        PromptResult result = await work.Result.WaitAsync(Limit);
        Assert.Equal((PromptEnd.Interrupted, "part:mk-part-alpha", "part:mk-part-alpha"), (result.End, result.Text, result.LastMessage));
        await Until(() => recorder.Values.OfType<PromptInterruptedEvent>().Any());
        Assert.Equal(["part:mk-part-alpha"], Messages(recorder));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Ask_IsOneAnswerAlsoWhenABackgroundTaskEndedUnheard(string kind)
    {
        IPromptSession session = await Create(kind);
        PromptAskOptions options = new() { Session = new PromptSessionOptions { IsShellAllowed = true, IsTaskFollowUpAllowed = true } };
        Task<PromptResult> asking = Harness.Prompter.Ask(Harness.Setup, "mk-work-alpha", options);
        await Busy();
        await Harness.EndTask(Harness.Prompter is FakePrompter fake ? fake.Asked[^1] : session);
        await Task.Delay(300);

        Harness.Release();

        Assert.Equal((PromptEnd.Answered, "re:mk-work-alpha"), ((await asking.WaitAsync(Limit)).End, (await asking).Text));
        Assert.Equal(0, Harness.Works());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Ask_TellsOfAFailureInTheResultAndLeavesNothing(string kind)
    {
        await Create(kind);
        await Harness.Prompter.Ask(Harness.Setup, "mk-say-first").WaitAsync(Limit);
        IReadOnlyList<string> before = Files();

        PromptResult result = await Harness.Prompter.Ask(Harness.Setup, "mk-fail-alpha").WaitAsync(Limit);

        Assert.Equal(PromptEnd.Failed, result.End);
        Assert.Contains("the model failed", result.Failure!.Message, StringComparison.Ordinal);
        Assert.Single(await Harness.Prompter.List());
        Assert.Equal(before, Files());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Ask_ThrowsForTheTokenOfTheCallerAndLeavesNothing(string kind)
    {
        await Create(kind);
        await Harness.Prompter.Ask(Harness.Setup, "mk-say-first").WaitAsync(Limit);
        IReadOnlyList<string> before = Files();
        using CancellationTokenSource source = new();

        Task<PromptResult> asked = Harness.Prompter.Ask(Harness.Setup, "mk-hold-alpha", null, source.Token);
        await Busy();
        Assert.Single(await Harness.Prompter.List());
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked.WaitAsync(Limit));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Harness.Prompter.Ask(Harness.Setup, "mk-say-beta", source.Token));
        Assert.Equal(0, Told("mk-say-beta"));
        Assert.Single(await Harness.Prompter.List());
        Assert.Equal(before, Files());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Ask_EndsWithThePrompterWhichWaitsUntilNothingIsLeft(string kind)
    {
        await (await Create(kind)).DisposeAsync();
        await Harness.Prompter.Ask(Harness.Setup, "mk-say-first").WaitAsync(Limit);
        IReadOnlyList<string> before = Files();
        Task<PromptResult> asked = Harness.Prompter.Ask(Harness.Setup, "mk-hold-alpha");
        await Busy();

        await Harness.Prompter.DisposeAsync().AsTask().WaitAsync(Limit);

        Assert.Equal(before, Files());
        PromptResult result = await asked.WaitAsync(Limit);
        Assert.Equal((PromptEnd.Failed, PromptFailureKind.Disposed), (result.End, result.Failure!.Kind));
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => Harness.Prompter.Ask(Harness.Setup, "mk-say-beta"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Ask_RefusesWhatCannotBeUsedAndLeavesNothing(string kind)
    {
        await Create(kind);
        IReadOnlyList<string> before = Files();
        Task Ask(PromptSetup setup, PromptAskOptions? options = null)
            => Harness.Prompter.Ask(setup, "mk-say-alpha", options).WaitAsync(Limit);

        await Assert.ThrowsAsync<ArgumentNullException>(() => Ask(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Harness.Prompter.Ask(Harness.Setup, null!));
        await PromptAssert.Fails(PromptFailureKind.WorkspaceMissing, () => Ask(Harness.Setup with { WorkspacePath = Harness.Temp.Combine("missing") }));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Ask(new LocalSetup()));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Ask(Harness.Setup, new PromptAskOptions { Session = new PromptSessionOptions { IsShellAllowed = true, IsWorkspaceWriteAllowed = false } }));
        await Assert.ThrowsAsync<ArgumentException>(() => Ask(Harness.Setup, new PromptAskOptions { Request = new PromptRequestOptions { Notes = [" "] } }));
        await Assert.ThrowsAsync<ArgumentException>(() => Ask(Harness.Setup, new PromptAskOptions { Request = new PromptRequestOptions { Schema = Schema("""{"type":"string"}""") } }));

        Assert.DoesNotContain("mk-say", Harness.Told(), StringComparison.Ordinal);
        Assert.Single(await Harness.Prompter.List());
        Assert.Equal(before, Files());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ATypedAsk_HasTheValueOrTellsThatTheAnswerDoesNotFit(string kind)
    {
        await Create(kind);

        PromptResult<Word> answered = await Harness.Prompter.Ask<Word>(Harness.Setup, "mk-json-alpha").WaitAsync(Limit);
        PromptResult<Word> generated = await Harness.Prompter.Ask(Harness.Setup, "mk-json-beta", (JsonTypeInfo<Word>)JsonSerializerOptions.Default.GetTypeInfo(typeof(Word))).WaitAsync(Limit);
        PromptResult<Word> wrong = await Harness.Prompter.Ask<Word>(Harness.Setup, "mk-wrong-gamma").WaitAsync(Limit);
        PromptResult<Word> failed = await Harness.Prompter.Ask<Word>(Harness.Setup, "mk-fail-delta").WaitAsync(Limit);
        PromptResult<Word> limited = await Harness.Prompter.Ask<Word>(Harness.Setup, "mk-json-epsilon", new PromptAskOptions { Request = new PromptRequestOptions { AllowedValues = new Dictionary<string, IReadOnlyList<string>> { ["word"] = ["other"] } } }).WaitAsync(Limit);

        Assert.Equal((PromptEnd.Answered, new Word("mk-json-alpha"), null), (answered.End, answered.Value, answered.Failure));
        Assert.Equal("""{"word":"mk-json-alpha"}""", answered.Text);
        Assert.Equal(new Word("mk-json-beta"), generated.Value);
        Assert.Equal((PromptEnd.Failed, null, PromptFailureKind.InvalidOutput), (wrong.End, wrong.Value, wrong.Failure!.Kind));
        Assert.Equal("""{"word":1}""", wrong.Text);
        Assert.Equal((PromptEnd.Failed, null), (failed.End, failed.Value));
        Assert.Contains("the model failed", failed.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal((PromptEnd.Failed, PromptFailureKind.InvalidOutput), (limited.End, limited.Failure!.Kind));
        Assert.Single(await Harness.Prompter.List());
    }

    private async Task<(PromptEnd End, string Text)> Ended(IPromptWork work)
    {
        PromptResult result = await work.Result.WaitAsync(Limit);
        return (result.End, result.Text);
    }

    [Fact]
    public async Task ARequestInAFork_LeavesTheHistoryFileOfTheSessionAsItWas()
    {
        IPromptSession session = await Create("real");
        await Ask(session, "mk-say-alpha");
        await session.Switch(Harness.Other);
        await session.Workspace.WriteText(".liveai-session/history.md", "the session's own");

        await Ask(session, "mk-say-beta", new PromptRequestOptions { Mode = PromptRequestMode.Fork });

        Assert.Equal("the session's own", await session.Workspace.ReadText(".liveai-session/history.md"));
        Assert.Equal(["history.md"], await session.Workspace.List(".liveai-session").Select(entry => entry.Path).ToListAsync());
    }

    [Fact]
    public async Task ARequestInAFork_OfASessionJustLoaded_FindsTheHistoryFileWritten()
    {
        IPromptSession session = await Create("real");
        await Ask(session, "mk-say-alpha");
        await session.Switch(Harness.Other);
        await Ask(session, "mk-say-beta");
        await session.DisposeAsync();
        IPromptSession loaded = await Load(session.Id);

        await Ask(loaded, "mk-say-gamma", new PromptRequestOptions { Mode = PromptRequestMode.Fork });

        Assert.Equal(["history.md"], await loaded.Workspace.List(".liveai-session").Select(entry => entry.Path).ToListAsync());
    }

    private async Task<IPromptSession> Create(string kind, PromptSessionOptions? options = null, TimeProvider? time = null)
    {
        harness = kind == "fake" ? new FakeSessionHarness(time) : new ClaudeSessionHarness(time);
        return Keep(await Harness.Prompter.Create(Harness.Setup, options));
    }

    private async Task<IPromptSession> Load(string id, PromptSessionOptions? options = null)
        => Keep(await Harness.Prompter.Load(id, options).WaitAsync(Limit));

    private async Task<PromptOpened> Open(string? id, PromptSetup setup, PromptSessionOptions? options = null)
    {
        PromptOpened opened = await Harness.Prompter.LoadOrCreate(id, setup, options).WaitAsync(Limit);
        Keep(opened.Session);
        return opened;
    }

    // What the library and the tool keep of conversations.
    private IReadOnlyList<string> Files()
        => [.. Harness.Kept.Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)).Order(StringComparer.Ordinal)];

    private (bool, bool, bool, bool, bool, bool) Switches(IPromptSession session)
        => (session.Configuration.IsSystemAccessAllowed, session.Configuration.IsWorkspaceWriteAllowed, session.Configuration.IsTaskFollowUpAllowed, session.Configuration.IsShellAllowed, session.Configuration.IsWebAllowed, session.Configuration.IsImageGenerationAllowed);

    private IPromptSession Keep(IPromptSession session)
    {
        open.Add(session);
        return session;
    }

    private Recorder<PromptEvent> Record(IPromptSession session)
    {
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        return recorder;
    }

    private async Task Close(IPromptSession session, bool isWaiting)
    {
        if (isWaiting)
        {
            await session.DisposeAsync();
        }
        else
        {
            session.Dispose();
        }
    }

    private Task<string> Ask(IPromptSession session, string input, PromptRequestOptions? options = null)
        => session.Request(input, options).WaitAsync(Limit);

    private Task Busy()
        => Until(() => Harness.IsBusy);

    private int Told(string note)
        => Regex.Count(Harness.Told(), note);

    private JsonElement Schema(string schema)
    {
        using JsonDocument document = JsonDocument.Parse(schema);
        return document.RootElement.Clone();
    }

    private IReadOnlyList<PromptSessionState> States(Recorder<PromptEvent> recorder)
        => [.. recorder.Values.OfType<PromptStateEvent>().Select(change => change.State)];

    private IReadOnlyList<string> Messages(Recorder<PromptEvent> recorder)
        => [.. recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text)];

    private async Task<List<PromptHistoryEntry>> History(IPromptSession session)
        => await session.GetHistory().ToListAsync();

    private async Task<List<string>> Newer(IPromptSession session, PromptHistoryEntry seen)
        => await session.GetHistory().NewerThan(seen.Point).Select(entry => entry.Text).ToListAsync();

    // The inputs as they are stored, newest first.
    private async Task<List<string>> Texts(IPromptSession session)
        => [.. (await History(session)).Where(entry => entry.Event is PromptInputEvent).Select(entry => entry.Text)];

    // The markers of the inputs, oldest first.
    private async Task<List<string>> Inputs(IPromptSession session)
        => [.. Enumerable.Reverse(await History(session)).Where(entry => entry.Event is PromptInputEvent).SelectMany(entry => Regex.Matches(entry.Text, "mk-[a-z]+-[a-z]+").Select(match => match.Value))];

    // The markers of the inputs and the messages, oldest first.
    private async Task<List<string>> Said(IPromptSession session)
        => [.. Enumerable.Reverse(await History(session)).SelectMany(entry => entry.Event is PromptInputEvent ? Regex.Matches(entry.Text, "mk-[a-z]+-[a-z]+").Select(match => match.Value) : [entry.Text])];

    private async Task Until(Func<bool> condition)
    {
        using CancellationTokenSource limit = new(Limit);

        while (!condition())
        {
            Assert.False(limit.IsCancellationRequested, "What the test waits for did not happen.");
            await Task.Delay(20);
        }
    }

    private sealed record Word([property: JsonPropertyName("word")] string Text);
}
