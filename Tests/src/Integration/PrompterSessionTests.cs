namespace Markwardt.LiveAi.Tests.Integration;

/// <summary>
/// What a prompter does with the stored sessions of a data folder: who may open them, what is stored of their keys, and what happens to the ones that were left.
/// </summary>
[Collection("Processes")]
public sealed class PrompterSessionTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly ScriptEngine engine;

    private readonly Prompter prompter;

    public PrompterSessionTests()
    {
        engine = new ScriptEngine(temp.Script("tool", "echo SESSION abc; echo REPLY ok; echo DONE")) { Models = [new PromptModel { Id = "sonnet" }] };
        prompter = Subject();
    }

    private string Data => temp.Combine("data");

    public void Dispose()
        => temp.Dispose();

    private Prompter Subject()
        => TestServices.MakePrompter(engine, Data);

    private string FileOf(string id)
        => Path.Combine(Data, "Sessions", $"{id}.json");

    private async Task<string> Closed(PromptSetup? setup = null, string? prompt = null)
    {
        await using IPromptSession session = await prompter.Create(setup ?? new ClaudeSetup());

        if (prompt is not null)
        {
            await session.Request(prompt);
        }

        return session.Id;
    }

    [Fact]
    public async Task ASessionThatIsOpen_CannotBeLoadedAgainByAnyPrompter()
    {
        await using IPromptSession session = await prompter.Create(new ClaudeSetup());

        await PromptAssert.Fails(PromptFailureKind.WrongState, () => prompter.Load(session.Id), "session_open");
        await Assert.ThrowsAsync<PromptException>(() => Subject().Load(session.Id));
        Assert.Equal("ok", await session.Request("still works"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Load_RightAfterDispose_WaitsForTheSessionToBeClosedAndFindsWhatItStored(bool same)
    {
        IPromptSession session = await prompter.Create(new ClaudeSetup());
        await session.Request("one");
        session.Configuration.Instructions = "changed last";

        session.Dispose();
        await using IPromptSession loaded = await (same ? prompter : Subject()).Load(session.Id);

        Assert.Equal("changed last", loaded.Configuration.Instructions);
    }

    [Fact]
    public async Task Delete_OfASessionThisPrompterHasOpen_ClosesItFirst()
    {
        IPromptSession session = await prompter.Create(new ClaudeSetup());
        await session.Request("one");

        Assert.True(await prompter.Delete(session.Id));

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => session.Request("two"));
        Assert.Empty(await prompter.List());
        Assert.False(File.Exists(FileOf(session.Id)));
        Assert.Equal(["abc"], engine.Deleted);
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, "Locks")));
    }

    [Fact]
    public async Task DeleteAndMove_OfASessionOpenElsewhere_FailAndLeaveItAlone()
    {
        await using IPromptSession session = await prompter.Create(new ClaudeSetup());

        await Assert.ThrowsAsync<PromptException>(() => Subject().Delete(session.Id));
        await Assert.ThrowsAsync<PromptException>(() => Subject().Move(session.Id, temp.Path));

        Assert.Equal("ok", await session.Request("still works"));
        Assert.Single(await prompter.List());
    }

    [Fact]
    public async Task ASessionOpenInAnotherProcess_IsRefused()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        string id = await Closed();
        Directory.CreateDirectory(Path.Combine(Data, "Locks"));
        using Process other = Process.Start(new ProcessStartInfo("flock", [Path.Combine(Data, "Locks", id), "sh", "-c", "echo held; read line"]) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        await other.StandardOutput.ReadLineAsync();

        await Assert.ThrowsAsync<PromptException>(() => prompter.Load(id));
        await Assert.ThrowsAsync<PromptException>(() => prompter.Delete(id));
        Assert.Equal(id, Assert.Single(await prompter.List()).Id);
        other.StandardInput.Close();
        await other.WaitForExitAsync();

        await using IPromptSession loaded = await prompter.Load(id);
    }

    [Fact]
    public async Task AFork_IsLockedAsWell_AndOneForASingleRequestLeavesNothing()
    {
        await using ClaudeStandIn tool = new();
        Prompter forking = TestServices.MakePrompter(tool.Engine, Data);
        await using IPromptSession session = await forking.Create(tool.Setup(temp.Path));
        await session.Request("mk-say-one");
        await using IPromptSession fork = await session.Fork();

        await Assert.ThrowsAsync<PromptException>(() => TestServices.MakePrompter(tool.Engine, Data).Load(fork.Id));
        await session.Request("mk-say-two", new PromptRequestOptions { Mode = PromptRequestMode.Fork });

        Assert.Equal(2, Directory.GetFiles(Path.Combine(Data, "Sessions")).Length);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(Data, "Locks")).Length);
    }

    [Fact]
    public async Task TheKeyOfTheEnvironment_IsNotStoredAndIsReadAgainAtTheNextLoad()
    {
        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "secret-one" });
        string id = await Closed(prompt: "one");
        Assert.Equal("secret-one", engine.Starts[^1].ApiKey);
        Assert.DoesNotContain("secret-one", await File.ReadAllTextAsync(FileOf(id)));

        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "secret-two" });
        await using IPromptSession loaded = await prompter.Load(id);
        await loaded.Request("two");

        Assert.Equal("secret-two", engine.Starts[^1].ApiKey);
        Assert.DoesNotContain("secret-", await File.ReadAllTextAsync(FileOf(id)));
    }

    [Fact]
    public async Task WithoutTheKeyOfTheEnvironment_LoadFailsClearly_AndListMoveAndDeleteWork()
    {
        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "secret" });
        string id = await Closed(prompt: "one");
        prompter.Reconfigure(new PromptEnvironment());

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => prompter.Load(id));
        Assert.Equal((PromptFailureKind.Authentication, "missing_environment"), (exception.Failure.Kind, exception.Failure.Code));
        await prompter.Move(id, temp.Path);
        Assert.Equal(temp.Path, Assert.Single(await prompter.List()).WorkspacePath);
        Assert.True(await prompter.Delete(id));
    }

    [Fact]
    public async Task TheKeyOfTheSetup_IsStoredAndKeptWhateverTheEnvironmentHas()
    {
        string id = await Closed(new ClaudeSetup { ApiKey = "own" });
        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "other" });

        await using IPromptSession loaded = await prompter.Load(id);
        await loaded.Request("one");

        Assert.Equal("own", engine.Starts[^1].ApiKey);
    }

    [Fact]
    public async Task ASessionThatUsedTheSignInOfTheTool_KeepsItWhenTheEnvironmentGetsAKey()
    {
        string id = await Closed();
        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "new" });

        await using IPromptSession loaded = await prompter.Load(id);
        await loaded.Request("one");

        Assert.Null(engine.Starts[^1].ApiKey);
    }

    [Fact]
    public async Task ASwitchToASetupWithoutAKey_TakesTheOneOfTheEnvironmentAndDoesNotStoreIt()
    {
        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "secret" });
        await using IPromptSession session = await prompter.Create(new ClaudeSetup { ApiKey = "own" });
        await session.Request("one");

        await session.Switch(new ClaudeSetup());
        await session.Request("two");

        Assert.Equal("secret", engine.Starts[^1].ApiKey);
        Assert.DoesNotContain("\"secret\"", await File.ReadAllTextAsync(FileOf(session.Id)));
    }

    [Fact]
    public async Task ATemporarySessionThatWasLeft_IsHiddenAndRemovedByTheNextProgramToOpenASession()
    {
        string id = await Closed(prompt: "one");
        string kept = await Closed();
        await MarkTemporary(id);
        Prompter next = Subject();

        Assert.Equal([kept], (await next.List()).Select(info => info.Id));
        await using IPromptSession session = await next.Create(new ClaudeSetup());
        await next.Swept;

        Assert.False(File.Exists(FileOf(id)));
        Assert.True(File.Exists(FileOf(kept)));
        Assert.Equal(["abc"], engine.Deleted);
    }

    [Fact]
    public async Task ATemporarySessionThatIsOpen_IsLeftAlone()
    {
        await using IPromptSession busy = await prompter.Create(new ClaudeSetup());
        await MarkTemporary(busy.Id);
        Prompter next = Subject();

        await using IPromptSession session = await next.Create(new ClaudeSetup());
        await next.Swept;

        Assert.True(File.Exists(FileOf(busy.Id)));
    }

    [Fact]
    public async Task Delete_WhileAStoredSessionIsUnreadable_KeepsTheConversationItMayNeed()
    {
        string id = await Closed(prompt: "one");
        await File.WriteAllTextAsync(FileOf(Guid.NewGuid().ToString("N")), "{ not json");

        Assert.True(await prompter.Delete(id));

        Assert.Empty(engine.Deleted);
        Assert.False(File.Exists(FileOf(id)));
    }

    [Fact]
    public async Task Delete_RemovesAWorkspaceTheAiLeftReadOnly()
    {
        IPromptSession session = await prompter.Create(new ClaudeSetup());
        string folder = Directory.CreateDirectory(Path.Combine(Data, "Workspaces", session.Id, "go/pkg")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "mod.go"), "x");
        await session.DisposeAsync();

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        Assert.True(await prompter.Delete(session.Id));

        Assert.False(Directory.Exists(Path.Combine(Data, "Workspaces", session.Id)));
    }

    [Fact]
    public async Task List_WritesNothing()
    {
        string id = await Closed();
        JsonObject content = JsonNode.Parse(await File.ReadAllTextAsync(FileOf(id)))!.AsObject();
        content["version"] = 6;
        content.Remove("fromEnvironment");
        content.Remove("isTemporary");
        await File.WriteAllTextAsync(FileOf(id), content.ToJsonString());
        string before = await File.ReadAllTextAsync(FileOf(id));

        Assert.Equal(id, Assert.Single(await prompter.List()).Id);

        Assert.Equal(before, await File.ReadAllTextAsync(FileOf(id)));
        Assert.Single(Directory.GetFiles(Path.Combine(Data, "Sessions")));
        await (await prompter.Load(id)).DisposeAsync();
        Assert.True(File.Exists($"{FileOf(id)}.v6.bak"));
    }

    [Fact]
    public async Task Read_WritesNothing()
    {
        string id = await Closed(prompt: "one");
        DateTime written = File.GetLastWriteTimeUtc(FileOf(id));
        string before = await File.ReadAllTextAsync(FileOf(id));

        Assert.Equal(id, (await Subject().Read(id)).Info.Id);

        Assert.Equal((before, written), (await File.ReadAllTextAsync(FileOf(id)), File.GetLastWriteTimeUtc(FileOf(id))));
        Assert.Single(Directory.GetFiles(Path.Combine(Data, "Sessions")));
    }

    [Fact]
    public async Task Prune_LeavesASessionThatIsOpenInAnotherPrompter()
    {
        string id = await Closed(prompt: "one");
        await using (IPromptSession open = await prompter.Load(id))
        {
            Assert.Empty(await Subject().Prune(TimeSpan.Zero));
            Assert.Equal("ok", await open.Request("two"));
        }

        Assert.Equal(id, Assert.Single(await Subject().Prune(TimeSpan.Zero)).Id);
        Assert.False(File.Exists(FileOf(id)));
        Assert.Equal(["abc"], engine.Deleted);
    }

    [Fact]
    public async Task Prune_LeavesASessionThatIsOpenInAnotherProcess()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        string id = await Closed();
        Directory.CreateDirectory(Path.Combine(Data, "Locks"));
        using Process other = Process.Start(new ProcessStartInfo("flock", [Path.Combine(Data, "Locks", id), "sh", "-c", "echo held; read line"]) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        await other.StandardOutput.ReadLineAsync();

        Assert.Empty(await prompter.Prune(TimeSpan.Zero));
        Assert.True(File.Exists(FileOf(id)));
        other.StandardInput.Close();
        await other.WaitForExitAsync();

        Assert.Equal(id, Assert.Single(await prompter.Prune(TimeSpan.Zero)).Id);
    }

    [Fact]
    public async Task Prune_LeavesASessionThatWasUsedOrOpenedWhileItWasChoosing()
    {
        string used = await Closed(prompt: "one");
        string opened = await Closed(prompt: "one");
        string unused = await Closed();
        IPromptSession? open = null;

        IReadOnlyList<PromptSessionInfo> pruned = await prompter.Prune(TimeSpan.Zero, info =>
        {
            // Stands for another thread or process that does this just then.
            if (info.Id == used)
            {
                Task.Run(async () => await (await Subject().Load(used)).DisposeAsync()).Wait();
            }
            else if (info.Id == opened)
            {
                open = Task.Run(() => Subject().Load(opened)).GetAwaiter().GetResult();
            }

            return true;
        });

        Assert.Equal(unused, Assert.Single(pruned).Id);
        Assert.Equal("ok", await open!.Request("two"));
        await open.DisposeAsync();
        Assert.Equal(new[] { used, opened }.Order(), (await prompter.List()).Select(info => info.Id).Order());
    }

    [Fact]
    public async Task Prune_LeavesTemporarySessionsToTheSweep()
    {
        string id = await Closed();
        await MarkTemporary(id);

        Assert.Empty(await prompter.Prune(TimeSpan.Zero));

        Assert.True(File.Exists(FileOf(id)));
    }

    [Fact]
    public async Task ASaveThatFailsDuringAPrompt_KeepsTheAnswerAndIsMadeUpForWhenTheSessionCloses()
    {
        await using (IPromptSession session = await prompter.Create(new ClaudeSetup()))
        {
            string sessions = Path.Combine(Data, "Sessions");
            Directory.Move(sessions, temp.Combine("away"));
            await File.WriteAllTextAsync(sessions, "in the way");

            Assert.Equal("ok", await session.Request("one"));

            File.Delete(sessions);
            Directory.Move(temp.Combine("away"), sessions);
        }

        string file = Directory.GetFiles(Path.Combine(Data, "Sessions")).Single();
        Assert.Contains("\"aiSessionId\": \"abc\"", await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task Create_WhenTheSessionCannotBeStored_FailsAndLeavesNoFolderAndNoLock()
    {
        Directory.CreateDirectory(Data);
        await File.WriteAllTextAsync(Path.Combine(Data, "Sessions"), "in the way");

        await PromptAssert.Fails(PromptFailureKind.Unknown, () => prompter.Create(new ClaudeSetup()));

        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(Data, "Workspaces")));
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, "Locks")));
    }

    [Fact]
    public async Task Test_OfASetupThatCannotWork_GivesAFailedResult()
    {
        PromptTestResult result = await prompter.Test(new LocalSetup());

        Assert.Equal((false, "invalid_setup"), (result.IsAvailable, result.Failure?.Code));
        await Assert.ThrowsAsync<ArgumentNullException>(() => prompter.Test(null!));
    }

    private async Task MarkTemporary(string id)
    {
        JsonObject content = JsonNode.Parse(await File.ReadAllTextAsync(FileOf(id)))!.AsObject();
        content["isTemporary"] = true;
        await File.WriteAllTextAsync(FileOf(id), content.ToJsonString());
    }
}
