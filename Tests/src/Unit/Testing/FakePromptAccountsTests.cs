namespace Markwardt.LiveAi.Tests.Unit.Testing;

public sealed class FakePromptAccountsTests
{
    private readonly ManualTime time = new();

    private readonly FakePrompter prompter;

    private readonly ClaudeSetup setup = new() { Account = Path.Combine(Path.GetTempPath(), "liveai-fake-account") };

    public FakePromptAccountsTests()
        => prompter = new FakePrompter { Time = time };

    [Fact]
    public async Task ASignIn_IsEndedByTheTest()
    {
        IPrompter real = prompter;
        Assert.Equal("missing_account", (await Assert.ThrowsAsync<PromptException>(() => real.Create(setup))).Failure.Code);
        await using IPromptSignIn signIn = await real.Accounts.SignIn(setup);
        await signIn.Enter("code");
        FakePromptSignIn played = Assert.Single(prompter.Accounts.SignIns);
        Assert.Equal("code", played.Entered);

        played.Complete(new PromptAccount { Name = "someone" });

        Assert.Equal("someone", (await signIn.Completion).Name);
        Assert.True((await real.GetStatus(setup)).IsSignedIn);
        Assert.False((await real.GetStatus(new ClaudeSetup())).IsSignedIn);
        Assert.True(await real.Accounts.Forget(setup));
        Assert.Null(await real.Accounts.Get(setup));
        Assert.False(await real.Accounts.Forget(setup));
    }

    [Fact]
    public async Task ASignIn_ExpiresByTheClockOfThePrompterAndCanFail()
    {
        await using IPromptSignIn late = await prompter.Accounts.SignIn(new CodexSetup { Account = setup.Account });
        Assert.NotNull(late.Code);
        time.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal("sign_in_expired", (await Assert.ThrowsAsync<PromptException>(() => late.Completion)).Failure.Code);

        await using IPromptSignIn refused = await prompter.Accounts.SignIn(setup);
        prompter.Accounts.SignIns[1].Fail("no");
        Assert.Equal("no", (await Assert.ThrowsAsync<PromptException>(() => refused.Completion)).Message);
    }

    [Fact]
    public async Task TheMachinesSignIn_HasToBeMeantAsInTheLibrary()
    {
        prompter.Accounts.Set(new ClaudeSetup(), new PromptAccount { Name = "me" });

        await Assert.ThrowsAsync<ArgumentException>(() => prompter.Accounts.SignOut(new ClaudeSetup()));
        Assert.Equal("me", (await prompter.GetStatus(new ClaudeSetup())).Account?.Name);
        await prompter.Accounts.SignOut(new ClaudeSetup(), true);
        Assert.Null(await prompter.Accounts.Get(new ClaudeSetup()));
    }

    [Fact]
    public async Task LocalModels_HaveNoAccountAndNeedNoModelToBeAskedAbout()
    {
        IPrompter real = prompter;

        Assert.True((await real.GetStatus(new LocalSetup())).IsInstalled);
        Assert.Empty(await real.GetWindows(new LocalSetup()));
        await PromptAssert.Fails(PromptFailureKind.Unsupported, () => real.Accounts.Get(new LocalSetup { Model = "m" }));
    }

    [Fact]
    public async Task Tools_AreThereUnlessTheTestSaysOtherwise()
    {
        prompter.Tools.Place(PromptProvider.Codex, null);
        Assert.False((await prompter.GetStatus(new CodexSetup())).IsInstalled);

        Assert.Equal("/usr/bin/codex", await prompter.Tools.Install(PromptProvider.Codex));

        Assert.True((await prompter.GetStatus(new CodexSetup())).IsInstalled);
        Assert.Equal([PromptProvider.Codex], prompter.Tools.Installed);
    }
}
