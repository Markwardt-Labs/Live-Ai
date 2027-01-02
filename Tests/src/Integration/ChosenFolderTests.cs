namespace Markwardt.LiveAi.Tests.Integration;

public sealed class ChosenFolderTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly ManualTime time = new();

    private readonly List<StoragePool> pools = [];

    private readonly List<string> reports = [];

    private string Workspace => temp.Combine("work");

    private string Data => temp.Combine("data");

    private string Chosen => temp.Combine("chosen");

    private string Other => temp.Combine("other");

    public Task InitializeAsync()
    {
        foreach (string folder in new[] { Workspace, Data, Chosen, Other })
        {
            Directory.CreateDirectory(folder);
        }

        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (StoragePool pool in pools)
        {
            await pool.DisposeAsync();
        }

        temp.Dispose();
    }

    [Fact]
    public async Task AChosenTemporaryFolder_IsTheOneFromTheStartAndNothingElseIsMade()
    {
        await using SessionTemp item = Temporary();

        Assert.True(item.IsChosen);
        Assert.Equal(Chosen, item.Existing);
        Assert.Equal(Chosen, item.Make());
        Assert.Empty(Directory.GetFileSystemEntries(Data));
        Assert.False(Directory.Exists(temp.Combine("shared")));
    }

    [Fact]
    public async Task AChosenTemporaryFolderThatIsGone_IsNotMadeAgainAndReportedOnce()
    {
        await using SessionTemp item = Temporary();
        SessionTempStore files = new(item);
        Directory.Delete(Chosen);

        Assert.Null(item.Existing);
        Assert.Null(item.Make());
        Assert.Null(item.Make());
        await Assert.ThrowsAsync<IOException>(() => files.WriteText("a.txt", "x"));
        Assert.False(Directory.Exists(Chosen));
        Assert.Contains("is gone", Assert.Single(reports));
    }

    [Fact]
    public async Task Dispose_EmptiesAChosenTemporaryFolderAndKeepsIt()
    {
        File.WriteAllText(Path.Combine(Other, "kept.txt"), "kept");
        SessionTemp item = Temporary();
        Directory.CreateDirectory(Path.Combine(Chosen, "sub/deeper"));
        File.WriteAllText(Path.Combine(Chosen, "sub/deeper/a.txt"), "x");
        File.WriteAllText(Path.Combine(Chosen, ".hidden"), "x");
        File.SetAttributes(Path.Combine(Chosen, "sub/deeper/a.txt"), FileAttributes.ReadOnly);
        Directory.CreateSymbolicLink(Path.Combine(Chosen, "link"), Other);

        await item.DisposeAsync();

        Assert.True(Directory.Exists(Chosen));
        Assert.Empty(Directory.GetFileSystemEntries(Chosen));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(Other, "kept.txt")));
        Assert.Empty(reports);
    }

    [Fact]
    public async Task Sweep_RemovesWhatIsUnusedInAChosenFolderWithoutWritingBesideIt()
    {
        await using SessionTemp item = Temporary();
        Directory.CreateDirectory(Path.Combine(Chosen, "old"));
        File.WriteAllText(Path.Combine(Chosen, "old/a.txt"), "x");
        File.WriteAllText(Path.Combine(Chosen, "used.txt"), "x");
        item.Make();
        item.Sweep();

        time.Advance(TimeSpan.FromMinutes(6));
        item.Touch("used.txt");
        time.Advance(TimeSpan.FromMinutes(6));
        item.Sweep();

        Assert.Equal([SessionTemp.MarkerName, "used.txt"], Directory.GetFileSystemEntries(Chosen).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["chosen", "data", "other", "work"], Directory.GetFileSystemEntries(temp.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AChosenSessionFolder_TakesWhatDoesNotFitAndLosesOnlyThatAtTheEnd()
    {
        File.WriteAllText(Path.Combine(Chosen, "own.txt"), "the application's");
        StoragePool pool = new(time, new PromptStorageSettings { MemoryLimit = 10 }, Data, reports.Add, Chosen);
        IStore store = pool.Create("session");
        await store.WriteText("a.txt", new string('a', 100));
        await pool.Settle();

        Assert.Equal(2, Directory.GetFiles(Chosen).Length);
        Assert.Equal(new string('a', 100), await store.ReadText("a.txt"));
        Assert.Empty(Directory.GetFileSystemEntries(Data));

        await pool.DisposeAsync();

        Assert.Equal(["own.txt"], Directory.GetFileSystemEntries(Chosen).Select(Path.GetFileName));
    }

    [Fact]
    public async Task AChosenSessionFolderThatIsGone_LeavesEverythingInMemory()
    {
        StoragePool pool = new(time, new PromptStorageSettings { MemoryLimit = 10 }, Data, reports.Add, temp.Combine("missing"));
        pools.Add(pool);
        IStore store = pool.Create("session");

        await store.WriteText("a.txt", new string('a', 100));
        await pool.Settle();

        Assert.Equal(new string('a', 100), await store.ReadText("a.txt"));
        Assert.False(Directory.Exists(temp.Combine("missing")));
        Assert.Contains("stay in memory", Assert.Single(reports));
    }

    [Fact]
    public void Rules_GiveFullPathsAndNothingWhenNothingIsChosen()
    {
        PromptFolderRules rules = new(Data);

        Assert.Null(rules.Check(null, null, [Workspace]));
        Assert.Equal(new PromptSessionFolders(Chosen, null), rules.Check(Chosen + "/", null, [Workspace]));
        Assert.Equal(new PromptSessionFolders(Chosen, Other), rules.Check(Chosen, Other, [Workspace]));
    }

    [Theory]
    [InlineData("chosen", "full path")]
    [InlineData("{root}/missing", "exists")]
    [InlineData("{root}/link", "not a link")]
    [InlineData("{root}/work", "apart from")]
    [InlineData("{root}/work/inner", "apart from")]
    [InlineData("{root}/through/inner", "apart from")]
    [InlineData("{root}", "the temporary folder of the system|apart from")]
    [InlineData("{root}/data", "data folder")]
    [InlineData("{root}/data/inner", "data folder")]
    [InlineData("/", "top of the file system")]
    [InlineData("{home}", "home folder")]
    [InlineData("{system}", "temporary folder of the system")]
    public void Rules_RefuseAFolderThatCannotBeEmptied(string folder, string reason)
    {
        Directory.CreateDirectory(Path.Combine(Workspace, "inner"));
        Directory.CreateDirectory(Path.Combine(Data, "inner"));
        Directory.CreateSymbolicLink(temp.Combine("link"), Other);
        Directory.CreateSymbolicLink(temp.Combine("through"), Workspace);
        string given = folder.Replace("{root}", temp.Path).Replace("{home}", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).Replace("{system}", Path.GetTempPath());
        PromptFolderRules rules = new(Data);

        foreach (PromptException exception in new[] { Assert.Throws<PromptException>(() => rules.Check(given, null, [Workspace])), Assert.Throws<PromptException>(() => rules.Check(null, given, [Workspace])) })
        {
            Assert.Equal("bad_folder", exception.Failure.Code);
            Assert.Matches(reason, exception.Message);
        }
    }

    [Fact]
    public void Rules_RefuseTwoFoldersThatOverlapAndAWorkspaceThatMovesIntoOne()
    {
        string inner = Directory.CreateDirectory(Path.Combine(Chosen, "inner")).FullName;
        PromptFolderRules rules = new(Data);
        PromptSessionFolders folders = new(Chosen, Other);

        Assert.Throws<PromptException>(() => rules.Check(Chosen, inner, []));
        Assert.Throws<PromptException>(() => rules.Check(inner, Chosen, []));
        Assert.Throws<PromptException>(() => rules.Check(Chosen, Chosen, []));
        rules.CheckWorkspace(folders, Workspace);
        Assert.Throws<PromptException>(() => rules.CheckWorkspace(folders, inner));
        Assert.Throws<PromptException>(() => rules.CheckWorkspace(folders, Other));
        Assert.Throws<PromptException>(() => rules.CheckWorkspace(folders, temp.Path));
    }

    [Fact]
    public async Task ASession_WorksInTheChosenFoldersAndEmptiesTheTemporaryOneWhenItCloses()
    {
        Prompter prompter = Prompter();
        IPromptSession session = await prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen, SessionStorageFolder = Other });

        await session.Workspace.WriteText(".liveai-temp/a.txt", "temporary");

        Assert.Equal(Chosen, session.Transient.TempFolder);
        Assert.Equal(Other, session.Transient.SessionStorageFolder);
        Assert.Equal("temporary", await File.ReadAllTextAsync(Path.Combine(Chosen, "a.txt")));
        Assert.Throws<ArgumentException>(() => session.Apply(new PromptSessionOptions { TempFolder = Chosen }));
        Assert.Throws<ArgumentException>(() => session.Apply(new PromptSessionOptions { SessionStorageFolder = Other }));
        await session.DisposeAsync();
        Assert.Empty(Directory.GetFileSystemEntries(Chosen));
        Assert.True(Directory.Exists(Other));
    }

    [Fact]
    public async Task ASession_IsNotMadeLoadedOrMovedWithFoldersThatOverlapItsWorkspace()
    {
        Prompter prompter = Prompter();
        string inside = Directory.CreateDirectory(Path.Combine(Workspace, "inside")).FullName;

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(Setup(), new PromptSessionOptions { TempFolder = inside }));
        Assert.Empty(await prompter.List());

        string id;

        await using (IPromptSession session = await prompter.Create(Setup()))
        {
            id = session.Id;
        }

        File.WriteAllText(Path.Combine(inside, "kept.txt"), "kept");
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Load(id, new PromptSessionOptions { TempFolder = inside }));

        await using (IPromptSession loaded = await prompter.Load(id, new PromptSessionOptions { TempFolder = Chosen }))
        {
            Assert.Equal(Chosen, loaded.Transient.TempFolder);
            await PromptAssert.Fails(PromptFailureKind.Configuration, () => loaded.Move(Chosen));
            Assert.Equal(Workspace, loaded.WorkspacePath);
        }

        Assert.Equal("kept", File.ReadAllText(Path.Combine(inside, "kept.txt")));
    }

    [Fact]
    public async Task ABranch_HasFoldersOfItsOwnThatAreApartFromThoseOfTheSession()
    {
        Prompter prompter = Prompter();
        await using IPromptSession session = await prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => session.Fork(new PromptForkOptions { TempFolder = Chosen }));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => session.Fork(new PromptForkOptions { SessionStorageFolder = Chosen }));

        await using IPromptSession plain = await session.Fork();
        await using IPromptSession branch = await session.Fork(new PromptForkOptions { TempFolder = Other });

        Assert.Null(plain.Transient.TempFolder);
        Assert.Equal(Other, branch.Transient.TempFolder);
    }

    [Fact]
    public async Task ASessionThatIsLoadedOrMade_TakesTheFoldersWithTheRestOfTheOptions()
    {
        Prompter prompter = Prompter();
        PromptOpened made = await prompter.LoadOrCreate(null, Setup(), new PromptSessionOptions { TempFolder = Chosen });
        string id = made.Session.Id;
        await made.Session.DisposeAsync();

        PromptOpened loaded = await prompter.LoadOrCreate(id, Setup(), new PromptSessionOptions { TempFolder = Other, Instructions = "be brief" });
        await using IPromptSession session = loaded.Session;

        Assert.False(loaded.IsNew);
        Assert.Equal(Other, session.Transient.TempFolder);
        Assert.Equal("be brief", session.Configuration.Instructions);
    }

    [Fact]
    public async Task TheFakePrompter_NotesTheFolders()
    {
        FakePrompter prompter = new();
        await using IPromptSession session = await prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });

        await using IPromptSession branch = await session.Fork(new PromptForkOptions { SessionStorageFolder = Other });

        Assert.Equal(Chosen, session.Transient.TempFolder);
        Assert.Null(branch.Transient.TempFolder);
        Assert.Equal(Other, branch.Transient.SessionStorageFolder);
        Assert.Throws<ArgumentException>(() => session.Apply(new PromptSessionOptions { TempFolder = Chosen }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("other")]
    public async Task ALoadThatFails_LeavesTheChosenTemporaryFolderAsItWas(string? apiKey)
    {
        CancellingTime clock = new();
        Prompter prompter = Prompter(clock);
        string id;

        await using (IPromptSession session = await prompter.Create(Setup()))
        {
            id = session.Id;
        }

        async Task Fail()
        {
            using CancellationTokenSource cancel = new();
            clock.Next = cancel;
            PromptSessionOptions options = new() { TempFolder = Chosen };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => apiKey is null ? prompter.Load(id, options, cancel.Token) : prompter.LoadOrCreate(id, new ClaudeSetup { WorkspacePath = Workspace, ApiKey = apiKey }, options, cancel.Token));
        }

        await Fail();
        Assert.Empty(Directory.GetFileSystemEntries(Chosen));

        File.WriteAllText(Path.Combine(Chosen, SessionTemp.MarkerName), "mark");
        File.WriteAllText(Path.Combine(Chosen, "left.txt"), "x");
        await Fail();
        Assert.Equal([SessionTemp.MarkerName, "left.txt"], Directory.GetFileSystemEntries(Chosen).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ATemporaryFolderWithFilesInIt_IsRefusedAndLeftAlone()
    {
        Prompter prompter = Prompter();
        string kept = Path.Combine(Chosen, "kept.txt");
        File.WriteAllText(kept, "kept");

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen }));

        Assert.Equal([kept], Directory.GetFileSystemEntries(Chosen));
    }

    [Fact]
    public void ATemporaryFolder_IsTakenWhenItIsBareOrHoldsTheMarkOfASession()
    {
        PromptFolderRules rules = new(null);
        Directory.CreateDirectory(Path.Combine(Chosen, "lost+found"));
        Assert.NotNull(rules.Check(Chosen, null, [Workspace]));

        File.WriteAllText(Path.Combine(Chosen, "left.txt"), "x");
        Assert.Throws<PromptException>(() => rules.Check(Chosen, null, [Workspace]));
        Assert.NotNull(rules.Check(null, Chosen, [Workspace]));

        File.CreateSymbolicLink(Path.Combine(Chosen, SessionTemp.MarkerName), Path.Combine(Chosen, "left.txt"));
        Assert.Throws<PromptException>(() => rules.Check(Chosen, null, [Workspace]));

        File.Delete(Path.Combine(Chosen, SessionTemp.MarkerName));
        File.WriteAllText(Path.Combine(Chosen, SessionTemp.MarkerName), "mark");
        Assert.NotNull(rules.Check(Chosen, null, [Workspace]));
    }

    [Fact]
    public async Task TheMark_IsThereWhileTheSessionIsAndOutlivesTheSweepAndACommandThatRemovesIt()
    {
        string marker = Path.Combine(Chosen, SessionTemp.MarkerName);
        SessionTemp item = Temporary();

        item.Claim();
        File.WriteAllText(Path.Combine(Chosen, "old.txt"), "x");
        item.Sweep();
        time.Advance(TimeSpan.FromMinutes(11));
        item.Sweep();

        Assert.Equal([marker], Directory.GetFileSystemEntries(Chosen));

        using (item.Command())
        {
            File.Delete(marker);
            File.WriteAllText(Path.Combine(Chosen, "made.txt"), "x");
        }

        Assert.True(File.Exists(marker));
        await item.DisposeAsync();
        Assert.Empty(Directory.GetFileSystemEntries(Chosen));
    }

    [Fact]
    public async Task ASessionThatDidNotClose_LeavesAFolderTheNextOneTakes()
    {
        File.WriteAllText(Path.Combine(Chosen, SessionTemp.MarkerName), "mark");
        File.WriteAllText(Path.Combine(Chosen, "left.txt"), "x");
        Prompter prompter = Prompter();

        IPromptSession session = await prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });
        Assert.Equal("x", await session.Workspace.ReadText(".liveai-temp/left.txt"));
        await session.DisposeAsync();

        Assert.Empty(Directory.GetFileSystemEntries(Chosen));
    }

    [Fact]
    public async Task ATemporaryFolderInUse_IsNotTakenByAnotherSessionUntilTheFirstIsClosed()
    {
        Prompter first = Prompter();
        Prompter second = new(temp.Combine("library2"), environment: new PromptEnvironment { ClaudeCommand = temp.Script("claude", string.Empty), ClaudeConfigFolder = temp.Combine("claude-config") });
        IPromptSession session = await first.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });
        await session.Workspace.WriteText(".liveai-temp/mine.txt", "x");

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => first.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen }));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => second.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen }));

        Assert.True(File.Exists(Path.Combine(Chosen, "mine.txt")));
        await session.DisposeAsync();
        await using IPromptSession next = await second.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });
        Assert.Equal(Chosen, next.Transient.TempFolder);
    }

    [Fact]
    public async Task ACopyOfTheChosenTemporaryFolder_TakesTheMarkAlongAsAnyFile()
    {
        await using IPromptSession session = await Prompter().Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });
        await session.Workspace.WriteText(".liveai-temp/a.txt", "x");

        await session.Workspace.Copy(".liveai-temp", "copied");

        Assert.Equal("x", File.ReadAllText(Path.Combine(Workspace, "copied", "a.txt")));
    }

    [Fact]
    public async Task TheFakePrompter_KeepsATemporaryFolderToOneSession()
    {
        FakePrompter prompter = new();
        IPromptSession session = await prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen }));

        await session.DisposeAsync();
        await using IPromptSession next = await prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });
    }

    [Fact]
    public async Task TheFakePrompter_RefusesTheFoldersThePrompterDoes()
    {
        FakePrompter prompter = new();
        File.WriteAllText(Path.Combine(Other, "kept.txt"), "kept");

        foreach (string folder in new[] { "relative", temp.Combine("missing"), Other, Workspace })
        {
            await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(Setup(), new PromptSessionOptions { TempFolder = folder }));
        }

        await using IPromptSession session = await prompter.Create(Setup(), new PromptSessionOptions { TempFolder = Chosen });
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => session.Fork(new PromptForkOptions { TempFolder = Chosen }));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => session.Move(Chosen));

        string third = Directory.CreateDirectory(temp.Combine("third")).FullName;
        await using IPromptSession plain = await prompter.Create(Setup());
        await using IPromptSession branch = await session.Fork(new PromptForkOptions { TempFolder = third });
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => plain.Fork(new PromptForkOptions { TempFolder = Chosen }));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(Setup(), new PromptSessionOptions { TempFolder = third }));
    }

    [Fact]
    public async Task TheFakesRequestInAFork_LeavesTheStorageOfTheSessionInPlace()
    {
        await using FakePromptSession session = new();
        session.Reply("answer");
        await session.Workspace.WriteText(".liveai-session/a.txt", "x");

        await session.Request("question", new PromptRequestOptions { Mode = PromptRequestMode.Fork });

        Assert.Equal("x", await session.Workspace.ReadText(".liveai-session/a.txt"));
    }

    private sealed class CancellingTime : TimeProvider
    {
        public CancellationTokenSource? Next { get; set; }

        // The first look at the clock during a load comes before the session is opened and stored.
        public override DateTimeOffset GetUtcNow()
        {
            Next?.Cancel();
            Next = null;
            return base.GetUtcNow();
        }
    }

    private SessionTemp Temporary()
    {
        StoragePool pool = new(time, new PromptStorageSettings { Retention = TimeSpan.FromMinutes(10) }, Data, reports.Add);
        pools.Add(pool);
        return new SessionTemp(pool, () => Workspace, temp.Combine("shared"), Chosen);
    }

    private Prompter Prompter(TimeProvider? clock = null)
        => new(temp.Combine("library"), time: clock, environment: new PromptEnvironment { ClaudeCommand = temp.Script("claude", string.Empty), ClaudeConfigFolder = temp.Combine("claude-config") });

    private ClaudeSetup Setup()
        => new() { WorkspacePath = Workspace };
}
