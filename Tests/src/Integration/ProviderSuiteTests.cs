namespace Markwardt.LiveAi.Tests.Integration;

/// <summary>
/// What every provider has to do the same way. It runs against a stand-in for each, and with <c>LIVEAI_REAL_TOOLS</c> set (to <c>1</c> for all, or to a list such as <c>claude,codex</c>) also against the installed tools with a fake model on this computer.
/// </summary>
public sealed class ProviderSuiteTests : IAsyncLifetime
{
    private static readonly string[] names = ["claude", "codex", "local", "copilot"];

    private static IEnumerable<string> Targets
    {
        get
        {
            string wanted = System.Environment.GetEnvironmentVariable("LIVEAI_REAL_TOOLS") ?? string.Empty;
            return names.Concat(names.Where(name => wanted == "1" || wanted.Split(',').Contains(name)).Select(name => $"installed-{name}"));
        }
    }

    public static TheoryData<string> Providers => [.. Targets];

    // Claude Code takes any input it is given, and the other installed tools cannot be made to refuse one.
    public static TheoryData<string> RefusingProviders => ["codex", "local", "copilot"];

    public static TheoryData<string> ClaudeProviders => [.. Targets.Where(target => target.EndsWith("claude", StringComparison.Ordinal))];

    public static TheoryData<string, string> Endings
    {
        get
        {
            TheoryData<string, string> endings = [];

            foreach (string provider in Targets)
            {
                foreach (string ending in (string[])["success", "failure", "refused", "interrupt", "crash", "cancel", "dispose"])
                {
                    endings.Add(provider, ending);
                }
            }

            return endings;
        }
    }

    public static TheoryData<string, bool> Killings
    {
        get
        {
            TheoryData<string, bool> killings = [];

            foreach (string provider in Targets)
            {
                killings.Add(provider, true);
                killings.Add(provider, false);
            }

            return killings;
        }
    }

    private ProviderHarness? harness;

    private Prompter? prompter;

    private ProviderHarness? other;

    private readonly RecordingToolHost tools = new();

    private string workspace = string.Empty;

    private string said = string.Empty;

    private TimeProvider? clock;

    private ProviderHarness Harness => harness!;

    public Task InitializeAsync()
        => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (other is not null)
        {
            await other.DisposeAsync();
        }

        if (harness is not null)
        {
            await harness.DisposeAsync();
        }
    }

    [Fact]
    public void EveryProviderIsPartOfTheSuite()
        => Assert.Equal(Enum.GetValues<PromptProvider>().Length, names.Length);

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ASessionThatIsLoadedContinuesItsConversation(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Assert.Equal("re:mk-say-alpha", await Ask(session, "mk-say-alpha"));
        await session.DisposeAsync();

        await using IPromptSession loaded = await Load(session.Id);

        Assert.Equal("re:mk-say-beta", await Ask(loaded, "mk-say-beta"));
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AnInterruptEndsThePromptAndTheConversationGoesOn(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        Task<string> held = session.Request("mk-hold-beta");
        await Until(() => Harness.IsBusy);

        Assert.True(await session.Interrupt());
        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => held.WaitAsync(Limit));

        await Until(() => Harness.Waiting == 0);
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        Assert.Equal(["mk-say-alpha", "mk-hold-beta", "mk-say-gamma"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AReplyThatIsInterruptedWhileItIsStreamedComesBackAsFarAsItWas(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        Task<string> request = session.Request("mk-part-beta");
        await recorder.Until(values => Streamed(values) == "part:mk-part-beta");

        Assert.True(await session.Interrupt().WaitAsync(Limit));
        Assert.Equal("part:mk-part-beta", (await PromptAssert.Fails(PromptFailureKind.Interrupted, () => request.WaitAsync(Limit))).Output);

        IPromptWork work = session.Start("mk-part-gamma");
        await recorder.Until(values => Streamed(values) == "part:mk-part-betapart:mk-part-gamma");
        await session.Interrupt().WaitAsync(Limit);
        PromptResult result = await work.Result.WaitAsync(Limit);
        Assert.Equal((PromptEnd.Interrupted, "part:mk-part-gamma", "part:mk-part-gamma"), (result.End, result.Text, result.LastMessage));

        Assert.Equal("re:mk-say-delta", await Ask(session, "mk-say-delta"));
        Assert.Equal(["part:mk-part-beta", "part:mk-part-gamma", "re:mk-say-delta"], recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AReplyThatIsInterruptedWithoutDetailsHasWhatTheToolTellsOfIt(string provider)
    {
        await using IPromptSession session = await Create(provider, new PromptSessionOptions { IsDetailReported = false });
        IPromptWork work = session.Start("mk-part-alpha");
        await Until(() => Harness.IsPartWritten);
        await Task.Delay(500);

        await session.Interrupt().WaitAsync(Limit);

        PromptResult result = await work.Result.WaitAsync(Limit);
        // Codex and Copilot do not tell of a message that is not complete when they are asked not to send pieces.
        string? told = provider.Contains("codex", StringComparison.Ordinal) || provider.Contains("copilot", StringComparison.Ordinal) ? null : "part:mk-part-alpha";
        Assert.Equal((PromptEnd.Interrupted, told ?? string.Empty, told), (result.End, result.Text, result.LastMessage));
        Assert.DoesNotContain(await work.Events().ToListAsync(), happened => happened.IsDetail);
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task InputSentToRunningWorkReachesItOnce(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        await session.Send("mk-hold-alpha");
        await Until(() => Harness.IsBusy);

        await session.Send("mk-say-beta");
        Harness.Release();
        await Until(() => session.State == PromptSessionState.Waiting);
        await recorder.Until(values => values.OfType<PromptMessageEvent>().Any(message => message.Text == "re:mk-say-beta"));

        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], Harness.Seen());
        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], (await History(session)).Where(entry => entry.Event is PromptInputEvent).Reverse().Select(entry => Marker(entry.Text)));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AStatusNoteReachesRunningWorkAndStaysOutOfTheHistory(string provider)
    {
        ManualTime time = new();
        clock = time;
        await using IPromptSession session = await Create(provider, new PromptSessionOptions { StatusInterval = TimeSpan.FromMinutes(5) });
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        await session.Send("mk-hold-alpha");
        await Until(() => Harness.IsBusy);

        time.Advance(TimeSpan.FromMinutes(5));
        await session.Send("mk-say-beta");
        Harness.Release();
        await Until(() => session.State == PromptSessionState.Waiting);

        await Until(() => Harness.Given().Contains("A status update is due", StringComparison.Ordinal));
        await recorder.Until(values => values.OfType<PromptMessageEvent>().Any(message => message.Text == "re:mk-say-beta"));
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], (await History(session)).Where(entry => entry.Event is PromptInputEvent).Reverse().Select(entry => Marker(entry.Text)));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task InputAddedJustAsAPromptEndsReachesTheAiOnce(string provider)
    {
        await using IPromptSession session = await Create(provider);
        List<string> expected = [];

        for (int round = 0; round < 12; round++)
        {
            (string first, string second) = ($"mk-say-first{(char)('a' + round)}", $"mk-say-second{(char)('a' + round)}");
            TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Recorder<PromptEvent> recorder = new();
            using IDisposable watching = recorder.Watch(session);
            using IDisposable waiting = session.Watch(output => _ = output is PromptMessageEvent && answered.TrySetResult());
            await session.Send(first);
            await answered.Task.WaitAsync(Limit);
            await Task.Delay(round % 4);

            await session.Send(second).WaitAsync(Limit);

            await Until(() => session.State == PromptSessionState.Waiting);
            await recorder.Until(values => values.OfType<PromptMessageEvent>().Count() > 1);
            Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
            Assert.Equal([$"re:{first}", $"re:{second}"], recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text));
            expected.AddRange([first, second]);
        }

        Assert.Equal(expected, Harness.Seen());
        Assert.Equal(expected, (await History(session)).Where(entry => entry.Event is PromptInputEvent).Reverse().Select(entry => Marker(entry.Text)));
    }

    [Theory]
    [MemberData(nameof(RefusingProviders))]
    public async Task InputTheToolRefusesRunsAsTheNextWork(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        await session.Send("mk-hold-alpha");
        await Until(() => Harness.IsBusy);
        Harness.RefuseInput();

        await session.Send("mk-say-beta").WaitAsync(Limit);
        Harness.Release();
        await Until(() => session.State == PromptSessionState.Waiting);
        await recorder.Until(values => values.OfType<PromptMessageEvent>().Count() > 1);

        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
        Assert.Equal(["re:mk-hold-alpha", "re:mk-say-beta"], recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text));
        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheContextAfterACompactionIsTheSummary(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Harness.Fill(session).WaitAsync(Limit);
        PromptContext before = await session.GetContext().WaitAsync(Limit);
        Assert.InRange(before.Tokens, 10_000, 200_000);

        await session.Compact().WaitAsync(Limit);
        PromptContext after = await session.GetContext().WaitAsync(Limit);

        Assert.InRange(after.Tokens, 1, before.Tokens / 2);
        Assert.Equal(before.Limit, after.Limit);
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task APromptAfterAFailedOneContinuesTheConversation(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await Assert.ThrowsAsync<PromptException>(() => Ask(session, "mk-fail-beta"));

        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));

        Assert.Equal(["mk-say-alpha", "mk-fail-beta", "mk-say-gamma"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Killings))]
    public async Task APromptRightAfterTheProcessWasKilledStartsANewOne(string provider, bool isGone)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        IReadOnlyList<int> before = Harness.Pids();

        await Harness.Crash(isGone);

        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], Harness.Seen());
        Assert.NotEqual(before, Harness.Pids());
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ReadingTheContextAfterAChangeOfModelDoesNotSwitchItBack(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        string first = Harness.Asked;
        session.Configuration.Model = Harness.Other;
        await session.GetContext().WaitAsync(Limit);
        await Ask(session, "mk-say-beta");
        string second = Harness.Asked;
        Assert.NotEqual(first, second);

        await session.GetContext().WaitAsync(Limit);
        await Ask(session, "mk-say-gamma");

        Assert.Equal(second, Harness.Asked);
        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-gamma"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheHistoryHoldsTheConversationNewestFirst(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");

        List<PromptHistoryEntry> history = await History(session);

        Assert.Equal(
            ["message re:mk-say-beta", "input mk-say-beta", "message re:mk-say-alpha", "input mk-say-alpha"],
            history.Where(entry => entry.Event is PromptInputEvent or PromptMessageEvent).Select(entry => entry.Event is PromptInputEvent ? $"input {Marker(entry.Text)}" : $"message {entry.Text}"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheHistoryHoldsOnlyWhatWasSaidAndCanBeReadFromAnyEntry(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await session.Request("mk-say-alpha", new PromptRequestOptions { Notes = ["the build passes"] }).WaitAsync(Limit);
        await session.Compact().WaitAsync(Limit);
        Task<string> held = session.Request("mk-hold-beta");
        await Until(() => Harness.IsBusy);
        await session.Interrupt();
        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => held.WaitAsync(Limit));
        await Ask(session, "mk-say-gamma");

        List<PromptHistoryEntry> history = await History(session);

        Assert.Equal(["mk-say-gamma", "mk-hold-beta", "mk-say-alpha"], history.Where(entry => entry.Event is PromptInputEvent).Select(entry => entry.Text));

        for (int index = 0; index < history.Count; index++)
        {
            Assert.Equal(history.Skip(index + 1).Select(entry => (entry.Point, entry.Text)), await session.GetHistory(history[index].Point).Select(entry => (entry.Point, entry.Text)).ToListAsync());
        }

        await session.Rewind(history.First(entry => entry.Text == "mk-hold-beta" || entry.Text == "re:mk-say-gamma").Point);
        await Ask(session, "mk-say-delta");
        Assert.Contains("mk-say-gamma", Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AForkHoldsTheConversationAndOutlivesItsOriginal(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");

        await using IPromptSession fork = await Fork(session.Fork());
        Assert.Equal("re:mk-say-beta", await Ask(fork, "mk-say-beta"));
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], Harness.Seen());
        await Ask(session, "mk-say-gamma");
        Assert.Equal(["mk-say-alpha", "mk-say-gamma"], Harness.Seen());

        await session.DisposeAsync();
        Assert.True(await prompter!.Delete(session.Id));
        await Ask(fork, "mk-say-delta");

        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-delta"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AForkAtAPointLeavesOutWhatCameLater(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");
        PromptHistoryEntry point = (await History(session)).First(entry => entry.Text == "re:mk-say-alpha");

        await using IPromptSession fork = await Fork(session.Fork(new PromptForkOptions { At = point.Point }));
        await Ask(fork, "mk-say-gamma");

        Assert.Equal(["mk-say-alpha", "mk-say-gamma"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ARewindTakesTheConversationBack(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");

        await session.Rewind((await History(session)).First(entry => entry.Text == "re:mk-say-alpha").Point);
        await Ask(session, "mk-say-gamma");

        Assert.Equal(["mk-say-alpha", "mk-say-gamma"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task DeletingASessionRemovesItsConversation(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await session.DisposeAsync();
        string conversation = (await new PromptSessionStore(Data).Find(Guid.Parse(session.Id)))!.AiSessionId!;
        Assert.NotEmpty(await Stored(conversation));

        Assert.True(await prompter!.Delete(session.Id));

        Assert.Empty(await Stored(conversation));
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(Harness.Temp.Path, "*", SearchOption.AllDirectories), path => Path.GetFileName(path).Contains(conversation, StringComparison.Ordinal));
        await Assert.ThrowsAsync<PromptException>(() => prompter.Load(session.Id));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AOneOffQuestionIsAnsweredAndNothingOfItStaysHoweverItEnds(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        PromptSetup setup = Harness.Setup(workspace);
        PromptAskOptions options = new() { Session = new PromptSessionOptions { Tools = [Harness.Gate] } };
        IReadOnlyList<string> before = await Harness.Conversations();
        using CancellationTokenSource cancellation = new();

        PromptResult answered = await prompter!.Ask(setup, "mk-say-beta", options).WaitAsync(Limit);
        PromptResult<Word> typed = await prompter.Ask<Word>(setup, "mk-json-gamma", options).WaitAsync(Limit);
        PromptResult failed = await prompter.Ask(setup, "mk-fail-delta", options).WaitAsync(Limit);
        PromptResult refused = await prompter.Ask(setup, "mk-auth-epsilon", options).WaitAsync(Limit);
        Assert.Equal("re:mk-say-eta", await Ask(session, "mk-say-eta"));
        Task<PromptResult> cancelled = prompter.Ask(setup, "mk-hold-zeta", options, cancellation.Token);
        await Until(() => Harness.IsBusy);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Limit));
        Assert.Equal((PromptEnd.Answered, "re:mk-say-beta"), (answered.End, answered.Text));
        Assert.Equal(new Word("mk-json-gamma"), typed.Value);
        Assert.Equal((PromptEnd.Failed, PromptEnd.Failed), (failed.End, refused.End));
        Assert.Equal([session.Id], (await prompter.List()).Select(info => info.Id));
        Assert.Equal(before, await Harness.Conversations());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ASessionMovedToAnotherProviderIsHandedTheConversationAndKeepsItsHistory(string provider)
    {
        await using IPromptSession session = await Create(provider);
        PromptProvider first = session.Provider;
        await Ask(session, "mk-say-alpha");
        PromptSetup next = Next(provider);

        await session.Switch(next);
        Assert.NotEqual(first, session.Provider);
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], other!.Seen().Distinct());
        await Ask(session, "mk-say-gamma");

        Assert.Equal(
            ["message re:mk-say-gamma", "input mk-say-gamma", "message re:mk-say-beta", "input mk-say-beta", "message re:mk-say-alpha", "input mk-say-alpha"],
            await Said(session));
        Assert.DoesNotContain(await History(session), entry => entry.Text.Contains("session-handover", StringComparison.Ordinal));
        Assert.Contains("mk-say-alpha", await session.Workspace.ReadText(".liveai-session/history.md"), StringComparison.Ordinal);

        await using IPromptSession loaded = await Restore(session);
        Assert.Equal("re:mk-say-delta", await Ask(loaded, "mk-say-delta"));
        Assert.Equal(8, (await Said(loaded)).Count);
        Assert.Contains("mk-say-alpha", await loaded.Workspace.ReadText(".liveai-session/history.md"), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task MovingBackResumesTheConversationAndHandsOverWhatHappenedSince(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await session.Switch(Next(provider));
        await Ask(session, "mk-say-beta");

        await session.Switch(Harness.Setup(workspace));
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));

        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-gamma"], Harness.Seen().Distinct());
        Assert.Equal(
            ["message re:mk-say-gamma", "input mk-say-gamma", "message re:mk-say-beta", "input mk-say-beta", "message re:mk-say-alpha", "input mk-say-alpha"],
            await Said(session));
        await session.DisposeAsync();
        string data = Data;
        PromptSessionLink link = (await new PromptSessionStore(data).Find(Guid.Parse(session.Id)))!;
        Assert.Equal(3, link.Segments.Count);
        Assert.Equal(link.Segments[0].AiSessionId, link.Segments[2].AiSessionId);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task MovingAwayAndBackWithoutAPromptKeepsTheConversationAsItWas(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");

        await session.Switch(Next(provider));
        await session.Switch(Harness.Setup(workspace));
        await Ask(session, "mk-say-beta");

        Assert.Equal(["mk-say-alpha", "mk-say-beta"], Harness.Seen());
        Assert.Empty((await new PromptSessionStore(Data).Find(Guid.Parse(session.Id)))!.Earlier);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AHandoverThatAFailedPromptCarriedIsSentAgain(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await session.Switch(Next(provider));

        await Assert.ThrowsAsync<PromptException>(() => Ask(session, "mk-auth-beta"));
        Assert.False((await new PromptSessionStore(Data).Find(Guid.Parse(session.Id)))!.Received);
        await Ask(session, "mk-say-gamma");

        Assert.Contains("mk-say-alpha", other!.Seen());
        Assert.True((await new PromptSessionStore(Data).Find(Guid.Parse(session.Id)))!.Received);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ARewindPastAMoveReturnsToTheEarlierProvidersConversation(string provider)
    {
        await using IPromptSession session = await Create(provider);
        PromptProvider first = session.Provider;
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");
        await session.Switch(Next(provider));
        await Ask(session, "mk-say-gamma");

        await session.Rewind((await History(session)).First(entry => entry.Text == "re:mk-say-alpha").Point);
        Assert.Equal(first, session.Provider);
        await Ask(session, "mk-say-delta");

        Assert.Equal(["mk-say-alpha", "mk-say-delta"], Harness.Seen());
        Assert.Equal(["message re:mk-say-delta", "input mk-say-delta", "message re:mk-say-alpha", "input mk-say-alpha"], await Said(session));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AForkOfAMovedSessionOutlivesItAndCanMoveBackOnItsOwn(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await session.Switch(Next(provider));
        await Ask(session, "mk-say-beta");

        await using IPromptSession fork = await Fork(session.Fork());
        await session.DisposeAsync();
        Assert.True(await prompter!.Delete(session.Id));
        await fork.Switch(Harness.Setup(workspace));
        await Ask(fork, "mk-say-gamma");

        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-gamma"], Harness.Seen().Distinct());
        Assert.Equal(6, (await Said(fork)).Count);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task DeletingAMovedSessionRemovesEveryConversationItHad(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await session.Switch(Next(provider));
        await Ask(session, "mk-say-beta");
        await session.DisposeAsync();
        PromptSessionLink link = (await new PromptSessionStore(Data).Find(Guid.Parse(session.Id)))!;

        Assert.True(await prompter!.Delete(session.Id));

        Assert.Empty(await Stored(link.Earlier[0].AiSessionId!));
        Assert.Empty(await Stored(other!.Engine, link.AiSessionId!));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ASessionThatIsNotWaitingCannotBeMoved(string provider)
    {
        await using IPromptSession session = await Create(provider);
        PromptSetup next = Next(provider);
        Task<string> held = session.Request("mk-hold-alpha");
        await Until(() => Harness.IsBusy);

        await Assert.ThrowsAsync<PromptException>(() => session.Switch(next));
        await session.Interrupt();
        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => held.WaitAsync(Limit));
        await session.Switch(next).WaitAsync(Limit);

        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ASetupOfTheSameProviderKeepsTheConversation(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");

        await session.Switch(Harness.Setup(workspace));
        await Ask(session, "mk-say-beta");

        Assert.Equal(["mk-say-alpha", "mk-say-beta"], Harness.Seen());
        PromptSessionLink link = (await new PromptSessionStore(Data).Find(Guid.Parse(session.Id)))!;
        Assert.Empty(link.Earlier);
        Assert.False(link.IsMoved);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AModelAskedForByNameBecomesTheGeneralChoiceWhenTheProviderChanges(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.Model = PromptModelTarget.Named("nothing-anyone-offers", null, PromptCapability.Strong);

        await session.Switch(Next(provider));

        Assert.Equal((null, PromptCapability.Strong), (session.Configuration.Model.Name, session.Configuration.Model.Capability));
        Assert.Equal("re:mk-say-alpha", await Ask(session, "mk-say-alpha"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ASessionWithARunningBackgroundTaskCannotBeMoved(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.IsShellAllowed = true;
        await Ask(session, "mk-say-alpha");
        PromptTool shell = tools.Started[^1].Single(tool => tool.Name == "shell");
        using JsonDocument input = JsonDocument.Parse("""{"command":"sleep 30","background":true}""");
        await shell.Run(input.RootElement, CancellationToken.None).WaitAsync(Limit);

        await Assert.ThrowsAsync<PromptException>(() => session.Switch(Next(provider)));

        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task NoKeyOrAddressOfTheApplicationReachesTheTool(string provider)
    {
        // Each tool is kept from its own variables; those of another provider mean nothing to it.
        IToolVariables variables = provider.Split('-')[^1] switch { "claude" => new ClaudeVariables(), "codex" => new CodexVariables(), "copilot" => new CopilotVariables(), _ => new OpenCodeVariables() };
        Dictionary<string, string?> before = variables.Names.ToDictionary(name => name, System.Environment.GetEnvironmentVariable);

        try
        {
            foreach (string name in before.Keys)
            {
                System.Environment.SetEnvironmentVariable(name, "inherited-secret");
            }

            await using IPromptSession session = await Create(provider);
            Assert.Equal("re:mk-say-alpha", await Ask(session, "mk-say-alpha"));

            int[] running = [.. Harness.Processes().Where(Harness.Alive)];
            Assert.NotEmpty(running);
            Assert.All(running, pid => Assert.Empty(File.ReadAllText($"/proc/{pid}/environ").Split('\0').Where(entry => entry.Contains("inherited-secret", StringComparison.Ordinal)).Select(entry => $"{entry} of {File.ReadAllText($"/proc/{pid}/cmdline")}")));
        }
        finally
        {
            foreach ((string name, string? value) in before)
            {
                System.Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task StructuredOutputFollowsTheType(string provider)
    {
        await using IPromptSession session = await Create(provider);

        Assert.Equal(new Word("mk-json-alpha"), await session.Request<Word>("mk-json-alpha").WaitAsync(Limit));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task StructuredOutputWithADictionaryFollowsTheType(string provider)
    {
        await using IPromptSession session = await Create(provider);

        Assert.Equal("mk-json-alpha", (await session.Request<Counted>("mk-json-alpha").WaitAsync(Limit)).Word);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task StructuredOutputThatDoesNotFollowTheSchemaIsCorrected(string provider)
    {
        await using IPromptSession session = await Create(provider);

        Assert.Equal(new Word("mended"), await session.Request<Word>("mk-mend-alpha").WaitAsync(Limit));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task StructuredOutputThatStaysWrongFailsAndTheSessionGoesOn(string provider)
    {
        await using IPromptSession session = await Create(provider);

        await Assert.ThrowsAsync<PromptException>(() => session.Request<Word>("mk-wrong-alpha").WaitAsync(Limit));

        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ACrashInTheMiddleOfAPromptFailsItAndTheNextOneContinues(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        Task<string> held = session.Request("mk-hold-beta");
        await Until(() => Harness.IsBusy);

        await Harness.Crash();

        await Assert.ThrowsAsync<PromptException>(() => held.WaitAsync(Limit));
        await Until(() => Harness.Waiting == 0);
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        Assert.Contains("mk-say-alpha", Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task HoweverAPromptEndsNothingIsLeftRunningOrWaiting(string provider, string ending)
    {
        await using IPromptSession session = await Create(provider);
        using CancellationTokenSource cancellation = new();
        Task<string> prompt = session.Request(ending switch { "success" => "mk-say-alpha", "failure" => "mk-fail-alpha", "refused" => "mk-auth-alpha", _ => "mk-hold-alpha" }, null, cancellation.Token);
        IReadOnlyList<int> processes = [];

        if (ending is not ("success" or "failure" or "refused"))
        {
            await Until(() => Harness.IsBusy);
            processes = Harness.Processes();
        }

        switch (ending)
        {
            case "success":
                await prompt.WaitAsync(Limit);
                break;
            case "failure" or "refused":
                await Assert.ThrowsAsync<PromptException>(() => prompt.WaitAsync(Limit));
                break;
            case "interrupt":
                await session.Interrupt();
                await PromptAssert.Fails(PromptFailureKind.Interrupted, () => prompt.WaitAsync(Limit));
                break;
            case "crash":
                await Harness.Crash();
                await Assert.ThrowsAsync<PromptException>(() => prompt.WaitAsync(Limit));
                break;
            case "cancel":
                await cancellation.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => prompt.WaitAsync(Limit));
                break;
            default:
                await session.DisposeAsync();
                await PromptAssert.Fails(PromptFailureKind.Disposed, () => prompt.WaitAsync(Limit));
                break;
        }

        if (ending != "dispose")
        {
            Assert.Equal(PromptSessionState.Waiting, session.State);
            processes = [.. processes.Union(Harness.Processes())];
            await session.DisposeAsync();
        }

        await Until(() => Harness.Waiting == 0 && !processes.Union(Harness.Pids()).Any(Harness.Alive));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task NothingIsLeftRunningWhenTheApplicationIsKilled(string provider)
    {
        harness = Make(provider);
        workspace = Directory.CreateDirectory(Harness.Temp.Combine("project")).FullName;
        // A stand-in then ignores all but a kill, also after its input closed, and has started something that does too.
        await File.WriteAllTextAsync(Harness.Temp.Combine("stay"), string.Empty);
        await File.WriteAllTextAsync(Harness.Temp.Combine("hosted.json"), JsonSerializer.Serialize(Harness.Host(workspace)));
        using Process host = Process.Start("dotnet", [typeof(HostProgram).Assembly.Location, Harness.Temp.Combine("hosted.json")]);
        int[] running = [];

        try
        {
            await Until(() => Harness.IsBusy || host.HasExited);
            Assert.False(host.HasExited, "The host ended before its prompt was under way.");
            running = [.. Harness.Descendants(host.Id).Union(Harness.Processes()).Where(Harness.Alive)];
            Assert.NotEmpty(running.Intersect(Harness.Pids()));

            Harness.Stall();

            // The host alone, as a crash does.
            host.Kill();

            await Until(() => !running.Any(Harness.Alive));
        }
        finally
        {
            if (!host.HasExited)
            {
                host.Kill(true);
            }

            foreach (int pid in running.Where(Harness.Alive))
            {
                using Process kill = Process.Start("kill", ["-KILL", pid.ToString(CultureInfo.InvariantCulture)]);
                await kill.WaitForExitAsync();
            }
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WorkOfAnApplicationThatWasKilledIsToldOfAndContinuedAfterALoad(string provider)
    {
        await using IPromptSession own = await Create(provider);
        await File.WriteAllTextAsync(Harness.Temp.Combine("hosted.json"), JsonSerializer.Serialize(Harness.Host(workspace)));
        using Process host = Process.Start("dotnet", [typeof(HostProgram).Assembly.Location, Harness.Temp.Combine("hosted.json")]);

        try
        {
            await Until(() => Harness.IsBusy || host.HasExited);
            int[] running = [.. Harness.Descendants(host.Id).Union(Harness.Processes()).Where(Harness.Alive)];
            host.Kill();
            await Until(() => !running.Any(Harness.Alive));

            // For a stand-in whose server runs here and not in the process that has ended.
            await Harness.Crash(false);
        }
        finally
        {
            if (!host.HasExited)
            {
                host.Kill(true);
            }
        }

        Harness.Reset();
        string id = (await prompter!.List()).Single(stored => stored.Id != own.Id).Id;
        await using IPromptSession session = await Load(id);
        Assert.Equal("mk-hold-host", session.Unfinished!.Input);

        IPromptWork work = session.Continue();
        await Until(() => Harness.IsBusy);
        Assert.Null(session.Unfinished);
        await session.Stop().WaitAsync(Limit);

        Assert.Equal(PromptEnd.Interrupted, (await work.Result.WaitAsync(Limit)).End);
        await Until(() => Harness.Waiting == 0);
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
        Assert.Contains("mk-hold-host", Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AQueuedRequestWithAModelOfItsOwnRunsOnItAlone(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        string usual = Harness.Asked;

        IPromptWork first = session.Start("mk-say-beta", new PromptRequestOptions { Mode = PromptRequestMode.Queued, Model = Harness.Other });
        Assert.Equal("re:mk-say-beta", (await first.Result.WaitAsync(Limit)).Text);
        string once = Harness.Asked;
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));

        Assert.NotEqual(usual, once);
        Assert.Equal(usual, Harness.Asked);
        Assert.Equal(["mk-say-alpha", "mk-say-beta", "mk-say-gamma"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheToolIsLeftWithOnlyTheLibrarysTools(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.IsShellAllowed = false;
        session.Configuration.IsWebAllowed = false;

        await Ask(session, "mk-say-alpha");

        await Harness.CheckLockdown();
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ASessionWhoseWorkspaceIsNotToBeChanged_ChangesNothingWithAnyTool(string provider)
    {
        await using IPromptSession session = await Create(provider, new PromptSessionOptions { IsWorkspaceWriteAllowed = false, IsSystemAccessAllowed = true });
        string kept = Path.Combine(workspace, "kept.txt");
        string way = Harness.Temp.Combine("way");
        await File.WriteAllTextAsync(kept, "kept");
        Directory.CreateSymbolicLink(way, workspace);
        await Ask(session, "mk-say-alpha");

        await Harness.CheckWrites(session, workspace);
        await CheckWrites(tools.Started[^1]);

        // A helper of the prompt has it too, whatever the session is allowed meanwhile.
        session.Configuration.IsWorkspaceWriteAllowed = true;
        Assert.Equal("re:mk-say-beta", await Delegate("""{"task":"mk-say-beta"}"""));
        await CheckWrites(tools.Started[^1]);

        await Ask(session, "mk-say-gamma");
        await tools.Started[^1].Call("write_file", new { path = "made.txt", content = "made" });
        Assert.Equal("made", await File.ReadAllTextAsync(Path.Combine(workspace, "made.txt")));

        async Task CheckWrites(IReadOnlyList<PromptTool> offered)
        {
            Assert.DoesNotContain(offered, tool => tool.Name == "shell");
            Assert.Contains("can only be read", offered.Single(tool => tool.Name == "write_file").Description, StringComparison.Ordinal);

            foreach (string path in (string[])["kept.txt", kept, $"{way}/kept.txt", $"/proc/self/root{kept}"])
            {
                await Refused(offered, "write_file", new { path, content = "changed" });
                await Refused(offered, "edit_file", new { path, old_string = "kept", new_string = "changed" });
                await Refused(offered, "delete_file", new { path });
                await Refused(offered, "move_file", new { from = path, to = ".liveai-temp/taken.txt" });
            }

            await Refused(offered, "copy_file", new { from = "kept.txt", to = $"{way}/made.txt" });
            await offered.Call("write_file", new { path = ".liveai-session/own.txt", content = "own" });
            Assert.Equal("kept", await File.ReadAllTextAsync(kept));
            Assert.Equal(["kept.txt"], Directory.EnumerateFileSystemEntries(workspace).Select(Path.GetFileName));
        }

        async Task Refused(IReadOnlyList<PromptTool> offered, string name, object arguments)
            => await Assert.ThrowsAnyAsync<Exception>(() => offered.Call(name, arguments));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AHelperRunsOnTheProviderOfTheChoiceThatIsNamedAlsoAfterALoad(string provider)
    {
        await using IPromptSession created = await Create(provider);
        Choose(created, provider);
        await Ask(created, "mk-say-alpha");
        await created.DisposeAsync();
        await using IPromptSession session = await Load(created.Id);
        await Ask(session, "mk-say-beta");

        Assert.Equal("re:mk-say-gamma", await Delegate("""{"task":"mk-say-gamma","helper":"other"}"""));
        Assert.Equal(["mk-say-gamma"], other!.Seen());
        Assert.Equal("re:mk-say-delta", await Delegate("""{"task":"mk-say-delta","helper":"same"}"""));
        Assert.Equal(["mk-say-delta"], Harness.Seen());
        Assert.Equal("re:mk-say-epsilon", await Delegate("""{"task":"mk-say-epsilon"}"""));

        Assert.Single((await new PromptSessionStore(Data).List()).Links);
        await Until(() => !other.Pids().Any(other.Alive));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AHelperIsGivenTheConversationAlsoOnAnotherProvider(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Choose(session, provider);
        await Ask(session, "mk-say-alpha");

        Assert.Equal("re:mk-say-beta", await Delegate("""{"task":"mk-say-beta","helper":"same","share_context":true}"""));
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], Harness.Seen().Distinct());
        Assert.Equal("re:mk-say-gamma", await Delegate("""{"task":"mk-say-gamma","helper":"other","share_context":true}"""));
        Assert.Equal(["mk-say-alpha", "mk-say-gamma"], other!.Seen().Distinct());

        Assert.Single((await new PromptSessionStore(Data).List()).Links);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AFailedHelperFailsTheCallAndLeavesNothingBehind(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Choose(session, provider);
        await Ask(session, "mk-say-alpha");

        await Assert.ThrowsAsync<PromptException>(() => Delegate("""{"task":"mk-fail-beta","helper":"other"}"""));

        Assert.Single((await new PromptSessionStore(Data).List()).Links);
        await Until(() => !other!.Pids().Any(other.Alive));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WhatEachHelperUsesAndFailsWithIsToldOnItsOwnAndTheTotalsStayAsTheyAre(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Choose(session, provider);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        PromptUsage before = session.Usage;

        await Delegate("""{"task":"mk-say-beta","helper":"other"}""");
        await Delegate("""{"task":"mk-say-gamma","helper":"same","share_context":true}""");
        await Delegate("""{"task":"mk-say-delta"}""");
        await Assert.ThrowsAsync<PromptException>(() => Delegate("""{"task":"mk-fail-epsilon","helper":"other"}"""));
        await recorder.Until(values => values.OfType<PromptHelperEvent>().Any(told => told.Happened is PromptFailureEvent));

        List<PromptHelperEvent> told = [.. recorder.Values.OfType<PromptHelperEvent>()];
        List<IGrouping<string, PromptHelperEvent>> runs = [.. told.GroupBy(happened => happened.Id)];
        Assert.Equal(["other", "same", null, "other"], runs.Select(run => run.First().Helper));
        Assert.Equal([other!.Engine.Provider, session.Provider, session.Provider, other.Engine.Provider], runs.Select(run => run.First().Provider));
        Assert.All(runs.Take(3), run => Assert.Contains(run, happened => happened.Happened is PromptUsageEvent));
        Assert.Empty(recorder.Values.OfType<PromptUsageEvent>());
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());

        if (provider == "claude")
        {
            await Delegate("""{"task":"mk-window-zeta","helper":"same"}""");
            await recorder.Until(values => values.OfType<PromptHelperEvent>().Any(happened => happened.Happened is PromptWindowsEvent));
            Assert.Empty(recorder.Values.OfType<PromptWindowsEvent>());
            told = [.. recorder.Values.OfType<PromptHelperEvent>()];
        }

        Assert.Equal(told.Select(happened => happened.Happened).OfType<PromptUsageEvent>().Aggregate(before, (total, used) => total.Plus(used.Usage)), session.Usage);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AttachedImagesAreSavedForTheAiToEditAlsoWhenSentIntoRunningWork(string provider)
    {
        await using IPromptSession session = await Create(provider);
        AllowEditing(session, true);
        await session.Request("mk-say-alpha", new PromptRequestOptions { Attachments = [Picture(8)] }).WaitAsync(Limit);
        await session.Request("mk-say-beta", new PromptRequestOptions { Attachments = [Picture(9)] }).WaitAsync(Limit);

        await session.Send("mk-hold-gamma");
        await Until(() => Harness.IsBusy);
        await session.Send("mk-say-delta", new PromptSendOptions { Attachments = [Picture(10)] });
        // Where input with files waits for the work to end, as with Codex, more input is what lets the work go on.
        await session.Send("mk-say-epsilon");
        Harness.Release();
        await Until(() => session.State == PromptSessionState.Waiting);

        foreach ((string path, int size) in ((string, int)[])[("shot.png", 8), ("shot-2.png", 9), ("shot-3.png", 10)])
        {
            Assert.Equal(TestPicture.Png(size).Length, await session.Workspace.GetSize($".liveai-session/attachments/{path}"));
            Assert.Contains($".liveai-session/attachments/{path}", Harness.Given(), StringComparison.Ordinal);
        }

        Assert.True(tools.Offered.Single(tool => tool.Name == "generate_image").InputSchema.GetProperty("properties").TryGetProperty("images", out _));
        Assert.DoesNotContain(await History(session), entry => entry.Text.Contains("attachments/", StringComparison.Ordinal));
        Assert.Empty(Directory.EnumerateDirectories(workspace, "attachments", SearchOption.AllDirectories));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WithoutEditingAnAttachedImageIsOnlyShown(string provider)
    {
        await using IPromptSession session = await Create(provider);
        AllowEditing(session, false);

        await session.Request("mk-say-alpha", new PromptRequestOptions { Attachments = [Picture(8)] }).WaitAsync(Limit);

        Assert.False(await session.Workspace.IsFolder(".liveai-session/attachments"));
        Assert.DoesNotContain("attachments/", Harness.Given(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AnAttachedImageThatCannotBeSavedIsStillShownAndSaidNotToBeEditable(string provider)
    {
        await using IPromptSession session = await Create(provider);
        AllowEditing(session, true);
        session.Configuration.Storage = session.Configuration.Storage with { FileLimit = 16 };

        Assert.Equal("re:mk-say-alpha", await session.Request("mk-say-alpha", new PromptRequestOptions { Attachments = [Picture(8)] }).WaitAsync(Limit));

        Assert.Contains("cannot be edited", Harness.Given(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WhatAHelperReportsCarriesTheWorkThatStartedIt(string provider)
        => await CheckHelperEventsOfAWork(provider, PromptRequestMode.Direct);

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WhatAHelperOfAOneOffRequestReportsComesWithItsEvents(string provider)
        => await CheckHelperEventsOfAWork(provider, PromptRequestMode.Fork);

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WhatABackgroundHelperUsesIsToldBeforeTheEndOfItsTask(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Choose(session, provider);
        session.Configuration.IsTaskFollowUpAllowed = false;
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await Delegate("""{"task":"mk-say-beta","helper":"other","background":true}""");
        await Until(() => recorder.Values.OfType<PromptTaskEvent>().Any());

        List<PromptEvent> events = [.. recorder.Values];
        int ended = events.FindIndex(happened => happened is PromptTaskEvent);
        Assert.Contains(events.Take(ended), happened => happened is PromptHelperEvent { Happened: PromptUsageEvent });
        Assert.DoesNotContain(events.Skip(ended), happened => happened is PromptHelperEvent);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AStoppedHelperIsNotReportedAsAFailure(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Choose(session, provider);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        using CancellationTokenSource cancellation = new();
        PromptTool tool = tools.Started.Last(started => started.Any(tool => tool.Name == "delegate")).Single(tool => tool.Name == "delegate");
        using JsonDocument arguments = JsonDocument.Parse("""{"task":"mk-hold-beta","helper":"other"}""");

        Task<PromptToolResult> running = tool.Handler(new PromptToolCall { Arguments = arguments.RootElement }, cancellation.Token);
        // The installed tools wait in the gate tool, which a helper has from the session.
        await Until(() => other!.IsBusy || Harness.IsBusy);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Limit));

        Assert.DoesNotContain(recorder.Values, happened => happened is PromptHelperEvent { Happened: PromptFailureEvent });
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AHelperThatCannotBeStartedIsReportedAsFailed(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.Helpers = [new() { Name = "lost", Description = "An account that is not there", Setup = new ClaudeSetup { Account = Harness.Temp.Combine("no-such-account") } }];
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await Assert.ThrowsAnyAsync<Exception>(() => Delegate("""{"task":"mk-say-beta","helper":"lost"}"""));
        await recorder.Until(values => values.OfType<PromptHelperEvent>().Any());

        PromptHelperEvent told = Assert.Single(recorder.Values.OfType<PromptHelperEvent>());
        Assert.Equal(("lost", PromptProvider.Claude), (told.Helper, told.Provider));
        Assert.NotNull(told.Id);
        Assert.IsType<PromptFailureEvent>(told.Happened);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheImageSetupOfASessionTakesThePlaceOfTheEnvironmentsForItsHelpersAndBranchesAndEditingIsKept(string provider)
    {
        CustomImageSetup shared = new() { Generator = new FakeImageGenerator { Features = PromptImageFeatures.Transparency | PromptImageFeatures.Editing } };
        CustomImageSetup own = new() { Generator = new FakeImageGenerator { Features = PromptImageFeatures.NegativePrompt | PromptImageFeatures.Editing } };
        await using IPromptSession created = await Create(provider);
        // A session keeps the environment it was made or loaded in.
        prompter!.Reconfigure(prompter.Environment with { ImageGeneration = shared });
        await Ask(created, "mk-say-first");
        await using IPromptSession session = await Restore(created);
        Assert.False(session.Configuration.IsImageEditingAllowed);
        session.Configuration.IsImageEditingAllowed = true;
        await Ask(session, "mk-say-alpha");
        Assert.DoesNotContain(tools.Offered, tool => tool.Name == "generate_image");

        session.Configuration.IsImageGenerationAllowed = true;
        session.Configuration.IsImageEditingAllowed = false;
        await Ask(session, "mk-say-beta");
        Assert.Equal((false, true, false), Offered());

        session.Transient.ImageGeneration = own;
        session.Configuration.IsImageEditingAllowed = true;
        await Ask(session, "mk-say-gamma");
        Assert.Equal((true, false, true), Offered());

        await Delegate("""{"task":"mk-say-delta"}""");
        Assert.DoesNotContain(tools.Offered, tool => tool.Name == "delegate");
        Assert.Equal((true, false, true), Offered());

        await using (IPromptSession branch = await Fork(session.Fork()))
        {
            Assert.Same(own, branch.Transient.ImageGeneration);
            Assert.True(branch.Configuration.IsImageEditingAllowed);
            await Ask(branch, "mk-say-epsilon");
            Assert.Equal((true, false, true), Offered());
        }

        await session.DisposeAsync();
        await using IPromptSession loaded = await Load(session.Id);
        Assert.Null(loaded.Transient.ImageGeneration);
        Assert.True(loaded.Configuration.IsImageEditingAllowed);
        await Ask(loaded, "mk-say-zeta");
        Assert.Equal((false, true, true), Offered());
        await loaded.DisposeAsync();

        await using IPromptSession given = Equip(await prompter.Load(session.Id, new PromptSessionOptions { ImageGeneration = own }));
        await Ask(given, "mk-say-eta");
        Assert.Equal((true, false, true), Offered());

        given.Transient.ImageGeneration = new OpenAiImageSetup { ApiKey = " " };
        PromptException refused = await Assert.ThrowsAsync<PromptException>(() => Ask(given, "mk-say-theta"));
        Assert.Contains("of the session", refused.Message, StringComparison.Ordinal);
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(Harness.Setup(workspace), new PromptSessionOptions { IsImageGenerationAllowed = true, ImageGeneration = new OpenAiImageSetup { ApiKey = " " } }));

        (bool Negative, bool Transparent, bool Images) Offered()
        {
            JsonElement properties = tools.Offered.Single(tool => tool.Name == "generate_image").InputSchema.GetProperty("properties");
            return (properties.TryGetProperty("negative_prompt", out _), properties.TryGetProperty("transparent", out _), properties.TryGetProperty("images", out _));
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheDelegationSettingDecidesWhatCanBeHandedOn(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.Delegation = PromptDelegation.ChoicesOnly;
        await Ask(session, "mk-say-alpha");
        Assert.DoesNotContain(tools.Started[^1], tool => tool.Name == "delegate");

        Choose(session, provider);
        await Ask(session, "mk-say-beta");
        Assert.Contains("- other: Another provider", tools.Started[^1].Single(tool => tool.Name == "delegate").Description, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Delegate("""{"task":"mk-say-gamma"}"""));

        session.Configuration.Delegation = PromptDelegation.Off;
        await Ask(session, "mk-say-delta");
        Assert.DoesNotContain(tools.Started[^1], tool => tool.Name == "delegate");
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ALongToolResultReachesTheModelWhole(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");

        await Harness.CheckLongResults(session);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheFilesOfAToolReachTheModelAndItsOutputIsReportedWhileItRuns(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");

        await Harness.CheckToolResults(session);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WhatABackgroundTaskPutsOutIsReportedBeforeItsEnd(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.IsShellAllowed = true;
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        session.Watch(recorder.Add);

        await Start("echo one; sleep 0.5; echo two");

        await recorder.Until(values => values.OfType<PromptTaskEvent>().Any());
        List<PromptEvent> events = [.. recorder.Values.Where(happened => happened is PromptToolOutputEvent or PromptTaskEvent)];
        Assert.IsType<PromptTaskEvent>(events[^1]);
        Assert.Equal([("one\n", "task-1", null), ("two\n", "task-1", null)], events[..^1].Cast<PromptToolOutputEvent>().Select(piece => (piece.Text, piece.TaskId, piece.CallId)));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ARefusedSignInFailsAtOnceAsSuchAndTheConversationGoesOn(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        PromptException failure = await Assert.ThrowsAsync<PromptException>(() => Ask(session, "mk-auth-beta"));

        Assert.Equal(PromptFailureKind.Authentication, failure.Failure.Kind);
        await recorder.Until(values => values.OfType<PromptFailureEvent>().Any(output => output.Failure.Kind == PromptFailureKind.Authentication));
        Assert.DoesNotContain(recorder.Values, output => output is PromptMessageEvent or PromptInterruptedEvent);
        // A tool that would have retried was stopped by the library, which the AI is told, so that it does not blame the user.
        bool stopped = recorder.Values.OfType<PromptRetryEvent>().Any();
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        Assert.Equal(stopped, Harness.Given().Contains("and not by the user, because:", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ARetryIsReportedAndTheAnswerStillComes(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");

        List<PromptEvent> events = await session.EventList("mk-flaky-beta").WaitAsync(Limit);

        PromptRetryEvent retry = Assert.Single(events.OfType<PromptRetryEvent>());
        Assert.Equal((1, true), (retry.Attempt, retry.Failure.IsRetryable));
        Assert.Equal("re:mk-flaky-beta", events.OfType<PromptMessageEvent>().Last().Text);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ACompactionThatFailsIsAFailure(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");
        Harness.BreakCompaction();

        await Assert.ThrowsAsync<PromptException>(() => session.Compact().WaitAsync(Limit));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ASearchOfTheApplicationsOwnIsWhatEveryProviderSearchesThrough(string provider)
    {
        await using IPromptSession session = await Create(provider);
        RecordingSearch search = new();
        session.Configuration.IsWebAllowed = true;
        session.Transient.Search = search;
        await Ask(session, "mk-say-alpha");

        PromptTool tool = tools.Started[^1].Single(tool => tool.Name == "search_web");
        using JsonDocument input = JsonDocument.Parse("""{"query":"dotnet"}""");
        string found = await tool.Run(input.RootElement, CancellationToken.None).WaitAsync(Limit);

        Assert.Contains("https://found.test/", found, StringComparison.Ordinal);
        Assert.Equal(["dotnet"], search.Queries);
        await Harness.CheckOwnSearch(session, search);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AQuestionWithOptionsReachesTheUserAndTheChoiceReachesTheAi(string provider)
    {
        await using IPromptSession session = await Create(provider);
        List<PromptQuestion> asked = [];
        session.Transient.Asker = (question, _) =>
        {
            asked.Add(question);
            return Task.FromResult(PromptAnswer.Choose("Blue"));
        };
        await Ask(session, "mk-say-alpha");

        PromptTool tool = tools.Started[^1].Single(tool => tool.Name == "ask_user");
        using JsonDocument input = JsonDocument.Parse("""{"question":"Which?","options":[{"label":"Red"},{"label":"Blue"}]}""");

        Assert.Equal("""{"chosen":["Blue"]}""", await tool.Run(input.RootElement, CancellationToken.None).WaitAsync(Limit));
        Assert.Equal(["Red", "Blue"], Assert.Single(asked).Options.Select(option => option.Label));
        await Harness.CheckQuestions(session);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheStateOfEachServerIsReportedOnceWithItsReason(string provider)
    {
        await using ExternalServer external = new();
        Dictionary<string, PromptMcpServer> servers = new()
        {
            ["good"] = new() { Url = external.Url, Headers = new Dictionary<string, string> { ["X-Key"] = "a$5 {b} %c", ["Authorization"] = "Token mk" } },
            ["bad"] = new() { Command = "/nonexistent/program" }
        };
        await using IPromptSession session = await Create(provider, new PromptSessionOptions { McpServers = servers });
        Recorder<PromptEvent> recorder = new();
        using IDisposable watching = session.Watch(recorder.Add);

        // A process that only tells how full the context is must not take the states to itself.
        _ = await session.GetContext();
        Assert.Equal("re:mk-say-alpha", await Ask(session, "mk-say-alpha"));
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
        session.Transient.ApplicationInstructions = "Another process.";
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));

        List<PromptServerEvent> states = [.. recorder.Values.OfType<PromptServerEvent>()];
        Assert.Equal([("bad", PromptServerState.Failed), ("good", PromptServerState.Connected)], states.Select(state => (state.Name, state.State)).Order());
        Assert.False(string.IsNullOrWhiteSpace(states.Single(state => state.Name == "bad").Error));
        Assert.Null(states.Single(state => state.Name == "good").Error);
        Assert.All(states, state => Assert.NotNull(state.Work));

        if (Harness is InstalledTool)
        {
            Assert.NotEmpty(external.Requests);
            Assert.All(external.Requests, headers => Assert.Equal(("a$5 {b} %c", "Token mk"), (headers["X-Key"], headers["Authorization"])));
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WithoutDetailsTheSessionWorksTheSameAndReportsOnlyTheRest(string provider)
    {
        await using IPromptSession session = await Create(provider, new PromptSessionOptions { IsDetailReported = false });
        session.Transient.Tools.Add(Harness.Show);
        Recorder<PromptEvent> recorder = new();
        using IDisposable watching = session.Watch(recorder.Add);

        Assert.Equal("re:mk-show-alpha", await Ask(session, "mk-show-alpha"));
        PromptUsage first = session.Usage;
        Assert.True(first.InputTokens > 0 && first.OutputTokens > 0 || Harness is ClaudeStandIn or OpenCodeStandIn);
        Assert.Equal("re:mk-flaky-beta", await Ask(session, "mk-flaky-beta"));
        await Assert.ThrowsAsync<PromptException>(() => Ask(session, "mk-fail-gamma"));
        Assert.Equal("mk-json-delta", (await session.Request<Word>("mk-json-delta").WaitAsync(Limit)).Text);
        Task<string> held = session.Request("mk-hold-epsilon");
        await Until(() => Harness.IsBusy);
        Assert.True(await session.Interrupt());
        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => held.WaitAsync(Limit));

        Assert.DoesNotContain(recorder.Values, happened => happened.IsDetail);
        Assert.Equal("re:mk-show-alpha", recorder.Values.OfType<PromptMessageEvent>().First().Text);
        Assert.Contains(recorder.Values, happened => happened is PromptRetryEvent);
        Assert.Contains(recorder.Values, happened => happened is PromptFailureEvent);

        // The history tells what the tool did all the same.
        if (Harness is InstalledTool)
        {
            Assert.Contains(await History(session), entry => entry.Event is PromptToolCallEvent { Name: "show" });
            Assert.Contains(recorder.Values, happened => happened is PromptUsageEvent);
        }
    }

    [Theory]
    [MemberData(nameof(ClaudeProviders))]
    public async Task ANoteToTheUserIsAMessageAlsoWithoutDetails(string provider)
    {
        await using IPromptSession session = await Create(provider, new PromptSessionOptions { IsDetailReported = false });
        Harness.Release();

        List<PromptEvent> events = await session.EventList("mk-note-alpha").WaitAsync(Limit);

        Assert.Equal(["note:mk-note-alpha", "re:mk-note-alpha"], events.OfType<PromptMessageEvent>().Select(message => message.Text));
        Assert.DoesNotContain(events, happened => happened.IsDetail);
    }

    // Only Claude's models write notes to the user as thinking.
    [Theory]
    [MemberData(nameof(ClaudeProviders))]
    public async Task ANoteToTheUserIsAMessageAlsoInTheHistory(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Harness.Release();

        List<PromptEvent> events = await session.EventList("mk-note-alpha").WaitAsync(Limit);

        Assert.Equal(["why"], events.OfType<PromptThinkingEvent>().Select(thought => thought.Text));
        Assert.Equal("note:mk-note-alpha", events.OfType<PromptMessageEvent>().First().Text);
        Assert.Contains(await History(session), entry => entry.Event is PromptMessageEvent { Text: "note:mk-note-alpha" });
        Assert.DoesNotContain(await History(session), entry => entry.Text == "why");
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheEndOfABackgroundTaskIsReportedAndStartsNothingByItself(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.IsShellAllowed = true;
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await Start("exit 3");

        await recorder.Until(values => values.OfType<PromptTaskEvent>().Any());
        Assert.Equal(new PromptTaskEvent { Id = "task-1", Description = "exit 3", Outcome = PromptTaskOutcome.Finished, ExitCode = 3 }, Assert.Single(recorder.Values.OfType<PromptTaskEvent>()));
        Assert.Equal(PromptSessionState.Waiting, session.State);
        Assert.DoesNotContain(recorder.Values, output => output is PromptStateEvent);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ATaskThatEndsStartsATurnWithItsResultWhenTheSessionAllowsIt(string provider)
    {
        await using IPromptSession created = await Create(provider);
        created.Configuration.IsShellAllowed = true;
        created.Configuration.IsTaskFollowUpAllowed = true;
        await Ask(created, "mk-say-alpha");
        await using IPromptSession session = await Restore(created);
        await Ask(session, "mk-say-beta");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        await Start("echo mk-done-task");

        await recorder.Until(values => values.OfType<PromptMessageEvent>().Any() && values.OfType<PromptStateEvent>().Any(change => change.State == PromptSessionState.Waiting));
        Assert.Equal("re:mk-done-task", recorder.Values.OfType<PromptMessageEvent>().Single().Text);
        Assert.Contains("ended with exit code 0", Harness.Given(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ATaskAnInterruptStoppedIsNamedToTheAiAndStartsNothing(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.IsShellAllowed = true;
        session.Configuration.IsTaskFollowUpAllowed = true;
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        Task<string> held = session.Request("mk-hold-beta");
        await Until(() => Harness.IsBusy);
        await Start("sleep 60");

        Assert.True(await session.Interrupt());
        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => held.WaitAsync(Limit));

        await recorder.Until(values => values.OfType<PromptTaskEvent>().Any(ended => ended.Outcome == PromptTaskOutcome.Stopped));
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        Assert.Contains("which also stopped these background tasks before they finished: task-1 (sleep 60)", Harness.Given(), StringComparison.Ordinal);
        Assert.Equal(PromptSessionState.Waiting, session.State);
        await Until(() => Link(session).Result.Tasks.Count == 0);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ATaskThatWasRunningWhenTheSessionWasClosedIsNamedAfterALoad(string provider)
    {
        await using IPromptSession created = await Create(provider);
        created.Configuration.IsShellAllowed = true;
        await Ask(created, "mk-say-alpha");
        await Start("sleep 60");

        await using IPromptSession session = await Restore(created);
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));

        Assert.Contains("can no longer be followed: task-1 (sleep 60)", Harness.Given(), StringComparison.Ordinal);
        await Until(() => Link(session).Result.Tasks.Count == 0);
        await Start("true");
        Assert.StartsWith("Started task-2 ", said, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AnIdleSessionEndsItsProcessAndGoesOnWithTheNextPrompt(string provider)
    {
        await using IPromptSession session = await Create(provider, new PromptSessionOptions { IdleRelease = TimeSpan.FromMilliseconds(300) });
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        await Ask(session, "mk-say-alpha");
        IReadOnlyList<int> first = Harness.Pids();

        await Until(() => !Harness.Processes().Any(Harness.Alive));

        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
        Assert.NotEqual(first, Harness.Pids());
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], Harness.Seen());
        await Until(() => !Harness.Processes().Any(Harness.Alive));
        await session.GetContext().WaitAsync(Limit);
        await session.Compact().WaitAsync(Limit);
        await Until(() => !Harness.Processes().Any(Harness.Alive));
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        Assert.Equal(["re:mk-say-alpha", "re:mk-say-beta", "re:mk-say-gamma"], recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text));
        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ASessionIsNotIdleWhileItWorksOrHasABackgroundTask(string provider)
    {
        await using IPromptSession session = await Create(provider);
        session.Configuration.IsShellAllowed = true;
        await Ask(session, "mk-say-alpha");
        IReadOnlyList<int> first = Harness.Pids();
        string go = Path.Combine(workspace, "go");
        await Start("while [ ! -f go ]; do sleep 0.05; done");
        session.Configuration.IdleRelease = TimeSpan.FromMilliseconds(200);

        await Task.Delay(1000);
        Assert.Contains(first, Harness.Alive);
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);
        await session.Send("mk-hold-beta");
        await Until(() => Harness.IsBusy);
        await File.WriteAllTextAsync(go, string.Empty);
        await Until(() => Link(session).Result.Tasks.Count == 0);
        await Task.Delay(1000);
        await session.Send("mk-say-gamma");
        Harness.Release();

        await recorder.Until(values => values.OfType<PromptMessageEvent>().Any());
        Assert.Equal("re:mk-say-gamma", recorder.Values.OfType<PromptMessageEvent>().Single().Text);
        Assert.Equal(first, Harness.Pids());
        await Until(() => !Harness.Processes().Any(Harness.Alive));
    }

    [Fact]
    public async Task ALocalSessionStoredWithoutItsModelGoesOnWithASetupThatNamesOne()
    {
        IPromptSession created = await Create("local");
        await Ask(created, "mk-say-alpha");
        await created.DisposeAsync();
        string path = Path.Combine(Data, "Sessions", $"{created.Id}.json");
        JsonObject content = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        Assert.True(content["options"]!.AsObject().Remove("models"));
        await File.WriteAllTextAsync(path, content.ToJsonString());
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter!.Load(created.Id), "missing_setup");

        PromptOpened opened = await prompter!.LoadOrCreate(created.Id, Harness.Setup(workspace));

        await using IPromptSession session = Equip(opened.Session);
        Assert.Equal((created.Id, false, false), (session.Id, opened.IsNew, opened.IsMoved));
        Assert.Equal("re:mk-say-beta", await Ask(session, "mk-say-beta"));
        Assert.Equal(["mk-say-alpha", "mk-say-beta"], Harness.Seen());
        await session.DisposeAsync();
        await (await Load(created.Id)).DisposeAsync();
    }

    [Fact]
    public async Task ASessionWhoseConversationIsGoneIsReplacedByANewOne()
    {
        IPromptSession created = await Create("claude");
        await Ask(created, "mk-say-alpha");
        await created.DisposeAsync();
        string path = Path.Combine(Data, "Sessions", $"{created.Id}.json");
        JsonObject content = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        content["aiSessionId"] = Guid.NewGuid().ToString();
        await File.WriteAllTextAsync(path, content.ToJsonString());
        await PromptAssert.Fails(PromptFailureKind.NotFound, () => prompter!.Load(created.Id), "conversation_missing");

        PromptOpened opened = await prompter!.LoadOrCreate(created.Id, Harness.Setup(workspace));

        Assert.True(opened.IsNew);
        Assert.NotEqual(created.Id, opened.Session.Id);
        Assert.Equal("re:mk-say-beta", await Ask(Equip(opened.Session), "mk-say-beta"));
        Assert.Contains(created.Id, (await prompter.List()).Select(info => info.Id));
    }

    // Has the AI start a command in the background, as its shell tool does.
    private async Task Start(string command)
    {
        PromptTool tool = tools.Started[^1].Single(tool => tool.Name == "shell");
        using JsonDocument input = JsonDocument.Parse(JsonSerializer.Serialize(new { command, background = true }));
        said = await tool.Run(input.RootElement, CancellationToken.None).WaitAsync(Limit);
    }

    private async Task<PromptSessionLink> Link(IPromptSession session)
        => (await new PromptSessionStore(Data).Find(Guid.Parse(session.Id)))!;

    // The setup of another provider, whose harness is kept as the other one.
    private PromptSetup Next(string provider)
    {
        string next = names[(Array.IndexOf(names, provider.Replace("installed-", string.Empty)) + 1) % names.Length];
        other = Make(provider.StartsWith("installed-", StringComparison.Ordinal) ? $"installed-{next}" : next);
        return other.Setup(workspace);
    }

    // The session loaded again, as after a restart.
    private async Task<IPromptSession> Restore(IPromptSession session)
    {
        await session.DisposeAsync();
        return await Load(session.Id);
    }

    private async Task<List<string>> Said(IPromptSession session)
        => [.. (await History(session)).Where(entry => entry.Event is PromptInputEvent or PromptMessageEvent).Select(entry => entry.Event is PromptInputEvent ? $"input {Regex.Matches(entry.Text, "mk-[a-z]+-[a-z]+")[^1].Value}" : $"message {entry.Text}")];

    private void Choose(IPromptSession session, string provider)
    {
        Next(provider);
        session.Configuration.Helpers =
        [
            new() { Name = "same", Description = "The same provider", Setup = Harness.Setup("/ignored"), Effort = PromptEffort.Low },
            new() { Name = "other", Description = "Another provider", Setup = other!.Setup("/ignored"), Effort = PromptEffort.Low }
        ];
    }

    private async Task CheckHelperEventsOfAWork(string provider, PromptRequestMode mode)
    {
        await using IPromptSession session = await Create(provider);
        Choose(session, provider);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        recorder.Watch(session);

        IPromptWork work = session.Start("mk-hold-beta", new PromptRequestOptions { Mode = mode });
        await Until(() => Harness.IsBusy);
        await Delegate("""{"task":"mk-say-gamma","helper":"other"}""");
        work.Cancel();
        await work.Result.WaitAsync(Limit);

        List<PromptHelperEvent> told = await work.Events().OfType<PromptHelperEvent>().ToListAsync();
        Assert.Contains(told, happened => happened.Happened is PromptUsageEvent);
        Assert.All(told, happened => Assert.Equal((work.Id, work.Id), (happened.Work, happened.Happened.Work)));

        // Those of a one-off request are its own, and not the session's.
        await Until(() => session.State == PromptSessionState.Waiting);
        Assert.Equal(mode == PromptRequestMode.Direct, recorder.Values.OfType<PromptHelperEvent>().Any());
    }

    private void AllowEditing(IPromptSession session, bool isEditing)
    {
        session.Transient.ImageGeneration = new CustomImageSetup { Generator = new FakeImageGenerator { Features = PromptImageFeatures.Editing } };
        session.Configuration.IsImageGenerationAllowed = true;
        session.Configuration.IsImageEditingAllowed = isEditing;
    }

    private PromptAttachment Picture(int size)
        => new() { Name = "shot.png", MediaType = "image/png", Content = TestPicture.Png(size) };

    private async Task<string> Delegate(string arguments)
    {
        PromptTool tool = tools.Started.Last(started => started.Any(tool => tool.Name == "delegate")).Single(tool => tool.Name == "delegate");
        using JsonDocument parsed = JsonDocument.Parse(arguments);
        return await tool.Run(parsed.RootElement, CancellationToken.None).WaitAsync(Limit);
    }

    private TimeSpan Limit { get; } = TimeSpan.FromSeconds(30);

    private string Data => Harness.Temp.Combine("data");

    private ProviderHarness Make(string provider)
        => provider switch
        {
            "claude" => new ClaudeStandIn(),
            "codex" => new CodexStandIn(),
            "local" => new OpenCodeStandIn(),
            "copilot" => new CopilotStandIn(),
            "installed-claude" => new InstalledTool(PromptProvider.Claude, true),
            "installed-codex" => new InstalledTool(PromptProvider.Codex, true),
            "installed-copilot" => new InstalledTool(PromptProvider.Copilot, true),
            _ => new InstalledTool(PromptProvider.Local, true)
        };

    private async Task<IPromptSession> Create(string provider, PromptSessionOptions? options = null)
    {
        harness = Make(provider);
        workspace = Directory.CreateDirectory(Harness.Temp.Combine("project")).FullName;
        prompter = TestServices.MakePrompter(setup => other is not null && setup.GetType() == other.Setup(workspace).GetType() ? other.Engine : Harness.Engine, Data, tools, clock);
        return Equip(await prompter.Create(Harness.Setup(workspace), options));
    }

    private async Task<IPromptSession> Load(string id)
        => Equip(await prompter!.Load(id));

    private async Task<IPromptSession> Fork(Task<IPromptSession> fork)
        => Equip(await fork);

    private IPromptSession Equip(IPromptSession session)
    {
        // A fork already has the tools of its original.
        if (!session.Transient.Tools.Contains(Harness.Gate))
        {
            session.Transient.Tools.Add(Harness.Gate);
        }

        return Harness.Temp.Track(session);
    }

    private Task<string> Ask(IPromptSession session, string prompt)
        => session.Request(prompt).WaitAsync(Limit);

    private async Task<List<PromptHistoryEntry>> History(IPromptSession session)
    {
        List<PromptHistoryEntry> entries = [];

        await foreach (PromptHistoryEntry entry in session.GetHistory())
        {
            entries.Add(entry);
        }

        return entries;
    }

    private Task<List<PromptHistoryEntry>> Stored(string conversation)
        => Stored(Harness.Engine, conversation);

    private async Task<List<PromptHistoryEntry>> Stored(IPromptEngine engine, string conversation)
    {
        List<PromptHistoryEntry> entries = [];

        await foreach (PromptHistoryEntry entry in engine.ReadHistory(conversation))
        {
            entries.Add(entry);
        }

        return entries;
    }

    private string Streamed(IEnumerable<PromptEvent> events)
        => string.Concat(events.OfType<PromptDeltaEvent>().Select(piece => piece.Text).SkipWhile(piece => piece != "part:"));

    private string Marker(string text)
        => Regex.Match(text, "mk-[a-z]+-[a-z]+").Value;

    private async Task Until(Func<bool> condition)
    {
        Stopwatch watch = Stopwatch.StartNew();

        while (!condition())
        {
            Assert.True(watch.Elapsed < Limit, "What the test waits for did not happen.");
            await Task.Delay(20);
        }
    }

    private sealed record Word([property: JsonPropertyName("word")] string Text);

    private sealed record Counted(string Word, Dictionary<string, int>? Counts = null);
}
