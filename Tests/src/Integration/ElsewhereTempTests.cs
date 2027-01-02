namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ElsewhereTempTests : IAsyncLifetime
{
    private readonly ElsewhereWorkspace workspace = new();

    private readonly FileOperations operations = new();

    private readonly PromptSessionFiles files;

    public ElsewhereTempTests()
        => files = new PromptSessionFiles(
            workspace.Here,
            new StoragePool(TimeProvider.System, new PromptStorageSettings(), null),
            ".liveai-session",
            ".liveai-temp",
            (folder, temporary) => new FileProgram(folder, workspace.Command, () => workspace, null, temporary),
            workspace.TempHere);

    public async Task InitializeAsync()
    {
        Write(workspace.There, "a.txt", "needle in the workspace");
        Write(workspace.TempThere, "t.txt", "needle in temp");
        Write(workspace.TempThere, "sub/u.cs", "needle below temp");
        Write(workspace.TempThere, "sub/.gitignore", "*.skip\n");
        Write(workspace.TempThere, "sub/v.skip", "needle skipped");
        workspace.Mirror();
        await files.Session.WriteText("s.txt", "needle in the session");
    }

    public async Task DisposeAsync()
    {
        await files.DisposeAsync();
        workspace.Dispose();
    }

    private IStore Files => files.View(true).Files;

    [Fact]
    public async Task Search_LooksThroughTheChosenFolderWhereTheCommandsRun()
    {
        string found = await operations.Search(Files, "needle");

        Assert.Equal("a.txt:1:needle in the workspace\n.liveai-session/s.txt:1:needle in the session\n.liveai-temp/t.txt:1:needle in temp\n.liveai-temp/sub/u.cs:1:needle below temp", found);
        Assert.All(workspace.Started, command => Assert.Equal(workspace.TempHere, command.TempFolder));
    }

    [Theory]
    [InlineData(".liveai-temp", false, ".liveai-temp/t.txt:1:needle in temp\n.liveai-temp/sub/u.cs:1:needle below temp")]
    [InlineData(".liveai-temp/sub", false, ".liveai-temp/sub/u.cs:1:needle below temp")]
    [InlineData(".liveai-temp/sub", true, ".liveai-temp/sub/u.cs:1:needle below temp\n.liveai-temp/sub/v.skip:1:needle skipped")]
    public async Task Search_InTheFolderStartsTheProgramOnce(string path, bool includesIgnored, string expected)
    {
        Assert.Equal(expected, await operations.Search(Files, "needle", path, null, false, includesIgnored));
        Assert.Single(workspace.Started);
    }

    [Fact]
    public async Task FindAndListingEverything_NameWhatIsInTheFolderAsHere()
    {
        Assert.Equal(".liveai-temp/sub/u.cs", await operations.Find(Files, "*.cs"));
        Assert.Equal([".gitignore", "u.cs", "v.skip"], (await Files.List(".liveai-temp/sub", true).ToListAsync()).Select(entry => entry.Path).Order(StringComparer.Ordinal));
        Assert.Equal(3, workspace.Started.Count);
    }

    [Theory]
    [InlineData("a.txt", ".liveai-temp/copy.txt", "temp/copy.txt", "needle in the workspace")]
    [InlineData(".liveai-temp/t.txt", "back.txt", "work/back.txt", "needle in temp")]
    [InlineData(".liveai-temp/sub", "taken", "work/taken/u.cs", "needle below temp")]
    [InlineData(".liveai-temp/sub", ".liveai-temp/again", "temp/again/u.cs", "needle below temp")]
    public async Task Copy_IsMadeWhereTheCommandsRun(string from, string to, string made, string content)
    {
        await operations.Copy(Files, from, to);

        string there = made.StartsWith("temp/", StringComparison.Ordinal) ? Path.Combine(workspace.TempThere, made[5..]) : Path.Combine(workspace.There, made[5..]);
        Assert.Equal(content, await File.ReadAllTextAsync(there));
        Assert.Single(workspace.Started);
        Assert.False(File.Exists(there.Replace(workspace.TempThere, workspace.TempHere, StringComparison.Ordinal).Replace(workspace.There, workspace.Here, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Copy_IsRefusedWhereItWouldBeHere()
    {
        IStore readOnly = files.View(true, true).Files;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => operations.Copy(readOnly, ".liveai-temp/t.txt", "copy.txt"));
        Assert.Empty(workspace.Started);
        await operations.Copy(readOnly, "a.txt", ".liveai-temp/copy.txt");
        Assert.True(File.Exists(Path.Combine(workspace.TempThere, "copy.txt")));
        await Assert.ThrowsAnyAsync<IOException>(() => operations.Copy(readOnly, "a.txt", ".liveai-temp/t.txt"));
        await Assert.ThrowsAsync<FileNotFoundException>(() => operations.Copy(readOnly, ".liveai-temp/missing", ".liveai-temp/x"));
        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => operations.Copy(Files, "a.txt", ".liveai-temp/../../x"));
    }

    [Fact]
    public async Task Move_BetweenTheWorkspaceAndTheFolderWorks()
    {
        Write(workspace.Here, "m.txt", "moved");

        await Files.Move("m.txt", ".liveai-temp/m.txt");

        Assert.Equal("moved", await File.ReadAllTextAsync(Path.Combine(workspace.TempHere, "m.txt")));
        Assert.False(File.Exists(Path.Combine(workspace.Here, "m.txt")));
    }

    [Theory]
    [InlineData("nest")]
    [InlineData("nest/app")]
    [InlineData(".liveai-temp/nest")]
    [InlineData(".liveai-temp/nest/app")]
    public async Task Delete_OfAFolderThatIsOrHoldsALink_KeepsWhatTheLinkLeadsTo(string path)
    {
        string kept = Linked(path.StartsWith(".liveai-temp", StringComparison.Ordinal) ? (workspace.TempThere, workspace.TempHere) : (workspace.There, workspace.Here));

        await Files.Delete(path);

        Assert.Equal("kept", await File.ReadAllTextAsync(kept));
        Assert.False(Path.Exists(path.StartsWith(".liveai-temp", StringComparison.Ordinal) ? Path.Combine(workspace.TempThere, path[13..]) : Path.Combine(workspace.There, path)));
        Assert.Single(workspace.Started);
    }

    [Fact]
    public async Task Disposing_EmptiesTheChosenFolderWhereTheCommandsRun()
    {
        string kept = Linked((workspace.TempThere, workspace.TempHere));

        await files.DisposeAsync();

        Assert.Equal("kept", await File.ReadAllTextAsync(kept));
        Assert.False(Directory.Exists(Path.Combine(workspace.TempThere, "nest")));
        Assert.False(Directory.Exists(Path.Combine(workspace.TempThere, "sub")));
        Assert.Equal(workspace.TempHere, Assert.Single(workspace.Started).TempFolder);
    }

    [Fact]
    public async Task Disposing_WithAStarterThatThrows_LeavesTheFolderAndLetsItBeTakenAgain()
    {
        StoragePool pool = new(TimeProvider.System, new PromptStorageSettings(), null);
        await files.DisposeAsync();
        workspace.Mirror();
        Write(workspace.TempHere, "nest/n.txt", "unused");
        SessionTemp first = new(pool, () => workspace.Here, chosen: workspace.TempHere, program: () => new FileProgram(new DiskStore(workspace.Here), workspace.Command, () => throw new NotSupportedException("no container"), null, () => workspace.TempHere));
        first.Claim();

        await first.DisposeAsync();

        Assert.True(File.Exists(Path.Combine(workspace.TempHere, SessionTemp.MarkerName)));
        SessionTemp second = new(pool, () => workspace.Here, chosen: workspace.TempHere);
        second.Claim();
        await second.DisposeAsync();
        await pool.DisposeAsync();
    }

    [Fact]
    public async Task ASweep_LeavesWhatIsMadeUnderAFolderItIsAboutToRemove()
    {
        ManualTime time = new();
        StoragePool pool = new(time, new PromptStorageSettings { Retention = TimeSpan.FromMinutes(10) }, null);
        await files.DisposeAsync();
        workspace.Mirror();
        Write(workspace.TempHere, "nest/n.txt", "unused");
        List<string> cleared = [];
        Mock<IFileProgram> there = new();
        there.Setup(mock => mock.Clear(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).Callback((IReadOnlyList<string> names, CancellationToken _) => cleared.AddRange(names)).Returns(Task.CompletedTask);
        // Asked for after the sweep has chosen what is unused, and before anything is removed.
        SessionTemp swept = new(pool, () => workspace.Here, chosen: workspace.TempHere, program: () =>
        {
            Write(workspace.TempHere, "nest/new.txt", "in use");
            return there.Object;
        });
        swept.Claim();

        swept.Sweep();
        time.Advance(TimeSpan.FromMinutes(11));
        swept.Sweep();
        swept.Abandon();
        await swept.DisposeAsync();

        Assert.StartsWith(".liveai-removed-", Assert.Single(cleared), StringComparison.Ordinal);
        Assert.Equal("in use", await File.ReadAllTextAsync(Path.Combine(workspace.TempHere, "nest/new.txt")));
        await pool.DisposeAsync();
    }

    [Fact]
    public async Task Disposing_WaitsForWhatASweepIsRemoving()
    {
        ManualTime time = new();
        StoragePool pool = new(time, new PromptStorageSettings { Retention = TimeSpan.FromMinutes(10) }, null);
        await files.DisposeAsync();
        Write(workspace.TempHere, "nest/n.txt", "unused");
        TaskCompletionSource removed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock<IFileProgram> there = new();
        there.Setup(mock => mock.Clear(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).Returns(removed.Task);
        SessionTemp swept = new(pool, () => workspace.Here, chosen: workspace.TempHere, program: () => there.Object);
        swept.Claim();
        swept.Sweep();
        time.Advance(TimeSpan.FromMinutes(11));
        swept.Sweep();
        // So that the end of the session has nothing of its own to remove.
        swept.Abandon();

        Task disposing = swept.DisposeAsync().AsTask();
        await Task.Delay(100);
        Assert.False(disposing.IsCompleted);
        removed.SetResult();

        await disposing.WaitAsync(TimeSpan.FromMinutes(1));
        await pool.DisposeAsync();
    }

    [Fact]
    public async Task Disposing_GivesUpOnAProgramThatDoesNotAnswer()
    {
        StoragePool pool = new(TimeProvider.System, new PromptStorageSettings(), null);
        await files.DisposeAsync();
        Write(workspace.TempHere, "nest/n.txt", "unused");
        Mock<IFileProgram> there = new();
        there.Setup(mock => mock.Clear(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).Returns((IReadOnlyList<string> _, CancellationToken cancellation) => Task.Delay(Timeout.Infinite, cancellation));
        SessionTemp temp = new(pool, () => workspace.Here, chosen: workspace.TempHere, program: () => there.Object) { ClearLimit = TimeSpan.FromMilliseconds(100) };
        temp.Claim();

        await temp.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromMinutes(1));

        Assert.True(File.Exists(Path.Combine(workspace.TempHere, SessionTemp.MarkerName)));
        await pool.DisposeAsync();
    }

    [Fact]
    public async Task ADeleteInATemporaryFolderThatIsGone_IsNotTakenForOneInTheWorkspace()
    {
        Write(workspace.There, ".liveai-temp/kept.txt", "kept");
        FileProgram program = new(new DiskStore(workspace.Here), workspace.Command, () => workspace, null, () => null);

        await Assert.ThrowsAsync<IOException>(() => program.Delete(".liveai-temp/kept.txt"));

        Assert.True(File.Exists(Path.Combine(workspace.There, ".liveai-temp/kept.txt")));
    }

    [Fact]
    public async Task Disposing_WithAProgramThatDoesNotWork_LeavesTheFoldersAndTheMark()
    {
        string kept = Linked((workspace.TempThere, workspace.TempHere));
        workspace.Command = "false";
        Write(workspace.TempHere, SessionTemp.MarkerName, "");

        await files.DisposeAsync();

        Assert.Equal("kept", await File.ReadAllTextAsync(kept));
        Assert.True(Directory.Exists(Path.Combine(workspace.TempHere, "nest")));
        Assert.True(File.Exists(Path.Combine(workspace.TempHere, SessionTemp.MarkerName)));
    }

    [Fact]
    public async Task Sweeping_RemovesUnusedFoldersWhereTheCommandsRun()
    {
        ManualTime time = new();
        StoragePool pool = new(time, new PromptStorageSettings { Retention = TimeSpan.FromMinutes(10) }, null);
        await files.DisposeAsync();
        workspace.Mirror();
        string kept = Linked((workspace.TempThere, workspace.TempHere));
        workspace.Started.Clear();
        SessionTemp swept = new(pool, () => workspace.Here, chosen: workspace.TempHere, program: () =>
        {
            // The two folders are copies here, where a mount would show the other name there too.
            if (Directory.EnumerateDirectories(workspace.TempHere, ".liveai-removed-*").SingleOrDefault() is { } aside && Directory.Exists(Path.Combine(workspace.TempThere, "nest")))
            {
                Directory.Move(Path.Combine(workspace.TempThere, "nest"), Path.Combine(workspace.TempThere, Path.GetFileName(aside)));
            }

            return new FileProgram(new DiskStore(workspace.Here), workspace.Command, () => workspace, null, () => workspace.TempHere);
        });
        swept.Claim();

        swept.Sweep();
        time.Advance(TimeSpan.FromMinutes(11));
        swept.Sweep();
        string nest = Path.Combine(workspace.TempThere, "nest");
        using CancellationTokenSource limit = new(TimeSpan.FromMinutes(1));

        // Before the end of the session, which would empty the folder whatever the sweep did.
        while (Directory.Exists(nest) || Directory.EnumerateDirectories(workspace.TempThere, ".liveai-removed-*").Any())
        {
            await Task.Delay(20, limit.Token);
        }

        await swept.DisposeAsync();

        Assert.Equal("kept", await File.ReadAllTextAsync(kept));
        await pool.DisposeAsync();
    }

    [Fact]
    public async Task AStarterThatDoesNotSayWhereTheFolderIs_FailsTheSearchAndSaysWhy()
    {
        workspace.SetsTemp = false;

        IOException exception = await Assert.ThrowsAsync<IOException>(() => operations.Search(Files, "needle"));

        Assert.Contains("LIVEAI_TEMP is not set", exception.Message);
    }

    [Fact]
    public async Task ASession_SearchesTheChosenFolderThroughTheProgram()
    {
        using TempFolder data = new();
        Prompter prompter = new(data.Combine("data"), environment: new PromptEnvironment { ClaudeCommand = data.Script("claude", string.Empty), ClaudeConfigFolder = data.Path, ToolProcesses = workspace, FileToolCommand = workspace.Command });
        // The folder is for one session at a time, so this one takes it over.
        await files.DisposeAsync();
        // What the program removed is gone from a real mount too, which the two folders here only stand in for.
        Directory.Delete(workspace.TempHere, true);
        Directory.CreateDirectory(workspace.TempHere);
        await using IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = workspace.Here }, new PromptSessionOptions { TempFolder = workspace.TempHere });

        string found = await operations.Search(((PromptSession)session).Files, "needle", ".liveai-temp");

        Assert.Contains("needle in temp", found);
        Assert.DoesNotContain("READ HERE", found);
    }

    private string Linked((string There, string Here) side)
    {
        string kept = Path.Combine(workspace.There, "precious", "kept.txt");
        Write(workspace.There, "precious/kept.txt", "kept");
        Directory.CreateDirectory(Path.Combine(side.There, "nest"));
        Directory.CreateSymbolicLink(Path.Combine(side.There, "nest", "app"), Path.GetDirectoryName(kept)!);
        Write(side.Here, "nest/app/kept.txt", "kept");
        return kept;
    }

    private void Write(string root, string path, string text)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}
