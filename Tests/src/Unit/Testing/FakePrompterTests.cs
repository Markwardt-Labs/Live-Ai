namespace Markwardt.LiveAi.Tests.Unit.Testing;

public sealed class FakePrompterTests
{
    [Fact]
    public async Task Create_MakesAFakeSessionWithTheKeyAndTheWorkspaceOfTheSetupAndRecordsThem()
    {
        using TempFolder folder = new();
        FakePrompter prompter = new();
        ClaudeSetup options = new() { ApiKey = "key", WorkspacePath = folder.Path };

        FakePromptSession session = (FakePromptSession)await prompter.Create(options);

        Assert.Equal(("key", folder.Path), (session.ApiKey, session.WorkspacePath));
        Assert.Equal([options], prompter.Created);
        Assert.Equal([session], prompter.Sessions);
    }

    [Fact]
    public async Task Create_UsesTheKeyOfTheEnvironmentUnlessTheSetupHasItsOwn()
    {
        FakePrompter prompter = new(new PromptEnvironment { ClaudeApiKey = "claude-env", CodexApiKey = "codex-env" });

        FakePromptSession claude = (FakePromptSession)await prompter.Create(new ClaudeSetup());
        FakePromptSession own = (FakePromptSession)await prompter.Create(new ClaudeSetup { ApiKey = "own" });
        FakePromptSession codex = (FakePromptSession)await prompter.Create(new CodexSetup());

        Assert.Equal(("claude-env", "own", "codex-env"), (claude.ApiKey, own.ApiKey, codex.ApiKey));
    }

    [Fact]
    public async Task Create_StartsTheConfigurationOfTheSessionWithTheOptions()
    {
        FakePrompter prompter = new();

        FakePromptSession session = (FakePromptSession)await prompter.Create(new ClaudeSetup(), new PromptSessionOptions { Model = PromptCapability.Strong, Effort = PromptEffort.Low, IsShellAllowed = true, IsSystemAccessAllowed = true, IsWebAllowed = true, IsImageGenerationAllowed = true, Instructions = "Be brief." });

        Assert.Equal((PromptCapability.Strong, PromptEffort.Low, true, true, true, true, "Be brief."), (session.Configuration.Model.Capability, session.Configuration.Effort.Effort!.Value, session.Configuration.IsShellAllowed, session.Configuration.IsSystemAccessAllowed, session.Configuration.IsWebAllowed, session.Configuration.IsImageGenerationAllowed, session.Configuration.Instructions));
    }

    [Fact]
    public async Task Create_TakesTheKeyOfCodexSetupAndNoneFromLocalSetup()
    {
        FakePrompter prompter = new();

        FakePromptSession codex = (FakePromptSession)await prompter.Create(new CodexSetup { ApiKey = "k" });
        FakePromptSession local = (FakePromptSession)await prompter.Create(new LocalSetup { Models = PromptCapabilityModels.All("m") });

        Assert.Equal(("k", null), (codex.ApiKey, local.ApiKey));
        Assert.Equal([PromptProvider.Codex, PromptProvider.Local], (await prompter.List()).Select(info => info.Provider).Order());
        Assert.Equal((PromptProvider.Codex, PromptProvider.Local), (codex.Provider, local.Provider));
    }

    [Fact]
    public async Task Ask_IsScriptedLikeAnySessionAndRecordsWhatWasAskedApartFromTheSessions()
    {
        Queue<string> answers = new(["""{"value":true}""", "second"]);
        FakePrompter prompter = new() { OnCreate = session => session.Reply(answers.Dequeue()) };
        ClaudeSetup setup = new() { ApiKey = "key" };

        PromptResult<bool> first = await prompter.Ask<bool>(setup, "allowed?", new PromptAskOptions { Session = new PromptSessionOptions { Instructions = "Be brief." } });
        PromptResult second = await prompter.Ask(new CodexSetup(), "why?");

        Assert.Equal((true, "second"), (first.Value, second.Text));
        Assert.Equal(["allowed?", "why?"], prompter.Asked.Select(session => session.Prompts.Single().Text));
        Assert.Equal([setup, new CodexSetup()], prompter.Asked.Select(session => session.Setup));
        Assert.Equal("Be brief.", prompter.Asked[0].Configuration.Instructions);
        Assert.All(prompter.Asked, session => Assert.True(session.IsDisposed));
        Assert.Empty(prompter.Sessions);
        Assert.Empty(prompter.Created);
        await PromptAssert.Fails(PromptFailureKind.NotFound, () => prompter.Load(prompter.Asked[0].Id), "session_missing");
    }

    [Fact]
    public async Task Ask_TellsOfAScriptedFailureAndOfAMissingScriptInTheResult()
    {
        PromptFailure failure = new() { Kind = PromptFailureKind.UsageLimit, Message = "used up" };
        FakePrompter failing = new() { OnCreate = session => session.Fail(failure) };

        PromptResult<int> failed = await failing.Ask<int>(new ClaudeSetup(), "count");
        PromptResult forgotten = await new FakePrompter().Ask(new ClaudeSetup(), "count");

        Assert.Equal((PromptEnd.Failed, failure, 0), (failed.End, failed.Failure, failed.Value));
        Assert.Equal(PromptEnd.Failed, forgotten.End);
        Assert.Contains("count", forgotten.Failure!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_CallsOnCreateBeforeReturningTheSessionSoItsAnswersCanBeScripted()
    {
        FakePrompter prompter = new() { OnCreate = session => session.Reply("scripted") };

        IPromptSession session = await prompter.Create(new ClaudeSetup());

        Assert.Equal("scripted", await session.Request("hi"));
    }

    [Fact]
    public async Task Create_RefusesNullAndSetupOfAKindTheLibraryDoesNotKnow()
    {
        FakePrompter prompter = new();

        await Assert.ThrowsAsync<ArgumentNullException>(() => prompter.Create(null!));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(new UnknownOptions()));
    }

    [Fact]
    public async Task List_DescribesTheSessionsNewestFirstAndSaysWhichWerePrompted()
    {
        ManualTime clock = new();
        FakePrompter prompter = new() { Time = clock };
        FakePromptSession first = (FakePromptSession)await prompter.Create(new ClaudeSetup());
        clock.Advance(TimeSpan.FromMinutes(1));
        await prompter.Create(new ClaudeSetup());
        first.Reply("x");
        await first.Request("go");

        IReadOnlyList<PromptSessionInfo> sessions = await prompter.List();

        Assert.Equal(2, sessions.Count);
        Assert.Equal(first.Id, sessions[1].Id);
    }

    [Fact]
    public async Task Load_RecordsWhenTheSessionWasLoadedAndListOrdersByItButMoveLeavesItAlone()
    {
        ManualTime clock = new();
        using TempFolder folder = new();
        FakePrompter prompter = new() { Time = clock };
        IPromptSession first = await prompter.Create(new ClaudeSetup());
        clock.Advance(TimeSpan.FromMinutes(1));
        IPromptSession second = await prompter.Create(new ClaudeSetup());
        DateTimeOffset created = (await prompter.List()).Single(info => info.Id == first.Id).LastLoaded;
        clock.Advance(TimeSpan.FromMinutes(1));
        await first.DisposeAsync();

        await prompter.Move(first.Id, folder.Path);

        Assert.Equal([second.Id, first.Id], (await prompter.List()).Select(info => info.Id));
        Assert.Equal(created, (await prompter.List()).Single(info => info.Id == first.Id).LastLoaded);

        await using IPromptSession loaded = await prompter.Load(first.Id);

        IReadOnlyList<PromptSessionInfo> sessions = await prompter.List();
        Assert.Equal([first.Id, second.Id], sessions.Select(info => info.Id));
        Assert.Equal(clock.GetUtcNow(), sessions[0].LastLoaded);
    }

    [Fact]
    public async Task Load_TakesTheKeyOfTheEnvironmentAsItIsNowAndFailsWithoutOne()
    {
        FakePrompter prompter = new(new PromptEnvironment { ClaudeApiKey = "first" });
        IPromptSession created = await prompter.Create(new ClaudeSetup());
        await created.DisposeAsync();

        prompter.Reconfigure(new PromptEnvironment());
        PromptException missing = await Assert.ThrowsAsync<PromptException>(() => prompter.Load(created.Id));
        Assert.Equal(PromptFailureKind.Authentication, missing.Failure.Kind);

        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "second" });
        Assert.Equal("second", ((FakePromptSession)await prompter.Load(created.Id)).ApiKey);
    }

    [Fact]
    public async Task Create_RefusesWhatTheLibraryRefuses()
    {
        FakePrompter prompter = new();

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(new LocalSetup()));
        await PromptAssert.Fails(PromptFailureKind.WorkspaceMissing, () => prompter.Create(new ClaudeSetup { WorkspacePath = "/no/such/folder" }));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => prompter.Create(new ClaudeSetup(), new PromptSessionOptions { Delegation = (PromptDelegation)99 }));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(new ClaudeSetup(), new PromptSessionOptions { IsShellAllowed = true, IsWorkspaceWriteAllowed = false }));
        Assert.Empty(prompter.Sessions);
    }

    [Fact]
    public async Task Test_OfASetupThatCannotWork_FailsWithoutThrowing()
    {
        FakePrompter prompter = new();

        PromptTestResult result = await prompter.Test(new LocalSetup());

        Assert.Equal((false, "invalid_setup"), (result.IsAvailable, result.Failure?.Code));
        Assert.False((await prompter.Test(new UnknownOptions())).IsAvailable);
        await Assert.ThrowsAsync<ArgumentNullException>(() => prompter.Test(null!));
    }

    [Fact]
    public async Task Test_RecordsTheSetupAndAnswersWithTheScriptedResult()
    {
        FakePrompter prompter = new();
        ClaudeSetup options = new();

        Assert.True((await prompter.Test(options)).IsAvailable);
        PromptTestResult failed = await prompter.FailTests("not signed in").Test(options);

        Assert.Equal(("not signed in", false), (failed.Error, failed.IsAvailable));
        Assert.Equal([options, options], prompter.Tests);
        PromptFailure missing = new() { Kind = PromptFailureKind.ToolMissing, Message = "not installed" };
        Assert.Same(missing, (await prompter.FailTests(missing).Test(options)).Failure);
    }

    [Fact]
    public async Task Create_AfterACancellation_Throws()
    {
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FakePrompter().Create(new ClaudeSetup(), cancellation: cancellation.Token));
    }

    private sealed record UnknownOptions : PromptSetup;
}
