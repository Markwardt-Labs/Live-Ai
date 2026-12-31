namespace Markwardt.LiveAi.Tests.Integration;

/// <summary>
/// What every provider has to do the same way. It runs against a stand-in for each, and with <c>LIVEAI_REAL_TOOLS</c> set (to <c>1</c> for all, or to a list such as <c>claude,codex</c>) also against the installed tools with a fake model on this computer.
/// </summary>
[Collection("Processes")]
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

    private ProviderHarness? harness;

    private Prompter? prompter;

    private ProviderHarness? other;

    private readonly RecordingToolHost tools = new();

    private string workspace = string.Empty;

    private string said = string.Empty;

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
        Task<List<PromptEvent>> held = session.EventList("mk-hold-beta");
        await Until(() => Harness.IsBusy);

        Assert.True(await session.Interrupt());
        List<PromptEvent> events = await held.WaitAsync(Limit);

        Assert.Single(events.OfType<PromptInterruptedEvent>());
        await Until(() => Harness.Waiting == 0);
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        Assert.Equal(["mk-say-alpha", "mk-hold-beta", "mk-say-gamma"], Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AnInterruptTheToolIgnoresStillEndsThePrompt(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        Task<List<PromptEvent>> held = session.EventList("mk-hold-beta");
        await Until(() => Harness.IsBusy);
        Harness.Freeze();

        Assert.True(await session.Interrupt().WaitAsync(Limit));
        List<PromptEvent> events = await held.WaitAsync(Limit);

        Assert.Single(events.OfType<PromptInterruptedEvent>());
        await Until(() => Harness.Waiting == 0);
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
        Assert.Contains("mk-say-alpha", Harness.Seen());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ACompactionCanBeInterrupted(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        await Ask(session, "mk-say-beta");
        Recorder<PromptEvent> recorder = new();
        session.Subscribe(recorder);
        Func<bool> isUnderWay = Harness.HoldCompaction();
        Task compacting = session.Compact();
        await Until(isUnderWay);

        Assert.True(await session.Interrupt().WaitAsync(Limit));
        await compacting.WaitAsync(Limit);

        await recorder.Until(values => values.Any(output => output is PromptInterruptedEvent));
        Harness.ResumeCompaction();
        Assert.Equal("re:mk-say-gamma", await Ask(session, "mk-say-gamma"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task InputSentToRunningWorkReachesItOnce(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Recorder<PromptEvent> recorder = new();
        session.Subscribe(recorder);
        await session.Send("mk-hold-alpha");
        await Until(() => Harness.IsBusy);

        await session.Send("mk-say-beta");
        Harness.Release();
        await Until(() => session.State == PromptSessionState.Waiting);

        Assert.Empty(recorder.Values.OfType<PromptFailureEvent>());
        Assert.Contains("re:mk-say-beta", recorder.Values.OfType<PromptMessageEvent>().Select(message => message.Text));
        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], Harness.Seen());
        Assert.Equal(["mk-hold-alpha", "mk-say-beta"], (await History(session)).Where(entry => entry.Event is PromptInputEvent).Reverse().Select(entry => Marker(entry.Text)));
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

        await using IPromptSession fork = await Fork(session.Fork(point));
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

        await session.Rewind((await History(session)).First(entry => entry.Text == "re:mk-say-alpha"));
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
        await Assert.ThrowsAsync<PromptSessionNotFoundException>(() => prompter.Load(session.Id));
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

        await Assert.ThrowsAsync<PromptSessionException>(() => Ask(session, "mk-auth-beta"));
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

        await session.Rewind((await History(session)).First(entry => entry.Text == "re:mk-say-alpha"));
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

        await Assert.ThrowsAsync<PromptSessionStateException>(() => session.Switch(next));
        await session.Interrupt();
        await held.WaitAsync(Limit);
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
        await shell.Handler(input.RootElement, CancellationToken.None).WaitAsync(Limit);

        await Assert.ThrowsAsync<PromptSessionStateException>(() => session.Switch(Next(provider)));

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

        await Assert.ThrowsAsync<PromptSessionOutputException>(() => session.Request<Word>("mk-wrong-alpha").WaitAsync(Limit));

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

        await Assert.ThrowsAsync<PromptSessionException>(() => held.WaitAsync(Limit));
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
                await Assert.ThrowsAsync<PromptSessionException>(() => prompt.WaitAsync(Limit));
                break;
            case "interrupt":
                await session.Interrupt();
                await prompt.WaitAsync(Limit);
                break;
            case "crash":
                await Harness.Crash();
                await Assert.ThrowsAsync<PromptSessionException>(() => prompt.WaitAsync(Limit));
                break;
            case "cancel":
                await cancellation.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => prompt.WaitAsync(Limit));
                break;
            default:
                // Disposing without waiting stops the work, where DisposeAsync alone would let it finish.
                session.Dispose();
                await session.DisposeAsync();
                await Assert.ThrowsAnyAsync<Exception>(() => prompt.WaitAsync(Limit));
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

        Assert.Single(await new PromptSessionStore(Data).List());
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

        Assert.Single(await new PromptSessionStore(Data).List());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AFailedHelperFailsTheCallAndLeavesNothingBehind(string provider)
    {
        await using IPromptSession session = await Create(provider);
        Choose(session, provider);
        await Ask(session, "mk-say-alpha");

        await Assert.ThrowsAsync<PromptSessionException>(() => Delegate("""{"task":"mk-fail-beta","helper":"other"}"""));

        Assert.Single(await new PromptSessionStore(Data).List());
        await Until(() => !other!.Pids().Any(other.Alive));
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
    public async Task ARefusedSignInFailsAtOnceAsSuchAndTheConversationGoesOn(string provider)
    {
        await using IPromptSession session = await Create(provider);
        await Ask(session, "mk-say-alpha");
        Recorder<PromptEvent> recorder = new();
        session.Subscribe(recorder);

        PromptSessionException failure = await Assert.ThrowsAsync<PromptSessionException>(() => Ask(session, "mk-auth-beta"));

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

        await Assert.ThrowsAsync<PromptSessionException>(() => session.Compact().WaitAsync(Limit));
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
        string found = await tool.Handler(input.RootElement, CancellationToken.None).WaitAsync(Limit);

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

        Assert.Equal("""{"chosen":["Blue"]}""", await tool.Handler(input.RootElement, CancellationToken.None).WaitAsync(Limit));
        Assert.Equal(["Red", "Blue"], Assert.Single(asked).Options.Select(option => option.Label));
        await Harness.CheckQuestions(session);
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
        session.Subscribe(recorder);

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
        session.Subscribe(recorder);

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
        session.Subscribe(recorder);
        Task<List<PromptEvent>> held = session.EventList("mk-hold-beta");
        await Until(() => Harness.IsBusy);
        await Start("sleep 60");

        Assert.True(await session.Interrupt());
        await held.WaitAsync(Limit);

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

    // Has the AI start a command in the background, as its shell tool does.
    private async Task Start(string command)
    {
        PromptTool tool = tools.Started[^1].Single(tool => tool.Name == "shell");
        using JsonDocument input = JsonDocument.Parse(JsonSerializer.Serialize(new { command, background = true }));
        said = await tool.Handler(input.RootElement, CancellationToken.None).WaitAsync(Limit);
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

    private async Task<string> Delegate(string arguments)
    {
        PromptTool tool = tools.Started.Last(started => started.Any(tool => tool.Name == "delegate")).Single(tool => tool.Name == "delegate");
        using JsonDocument parsed = JsonDocument.Parse(arguments);
        return await tool.Handler(parsed.RootElement, CancellationToken.None).WaitAsync(Limit);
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
            "installed-claude" => new InstalledTool(PromptProvider.Claude),
            "installed-codex" => new InstalledTool(PromptProvider.Codex),
            "installed-copilot" => new InstalledTool(PromptProvider.Copilot),
            _ => new InstalledTool(PromptProvider.Local)
        };

    private async Task<IPromptSession> Create(string provider)
    {
        harness = Make(provider);
        workspace = Directory.CreateDirectory(Harness.Temp.Combine("project")).FullName;
        prompter = TestServices.MakePrompter(setup => other is not null && setup.GetType() == other.Setup(workspace).GetType() ? other.Engine : Harness.Engine, Data, tools);
        return Equip(await prompter.Create(Harness.Setup(workspace)));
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
