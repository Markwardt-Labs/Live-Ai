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
        await using IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = workspace.Here }, new PromptSessionOptions { TempFolder = workspace.TempHere });

        string found = await operations.Search(((PromptSession)session).Files, "needle", ".liveai-temp");

        Assert.Contains("needle in temp", found);
        Assert.DoesNotContain("READ HERE", found);
    }

    private void Write(string root, string path, string text)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}
