namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ElsewhereTests : IDisposable
{
    private readonly ElsewhereWorkspace workspace = new();

    private readonly TempFolder local = new();

    private readonly TempFolder outside = new();

    private readonly FileOperations operations = new();

    public ElsewhereTests()
    {
        File.WriteAllText(outside.Combine("secret.txt"), "needle outside");

        foreach (string root in new[] { workspace.There, Local })
        {
            Directory.CreateDirectory(root);
            Write(root, "b.txt", "one\r\nneedle two\r\n");
            Write(root, "a.txt", "Needle\n");
            Write(root, ".github/x.yml", "needle early");
            Write(root, "src/deep/a.cs", "x\ny\nneedle in deep\n");
            Write(root, "src/z.cs", "needle in z " + new string('w', 299) + "\U0001F600 end");
            Write(root, "umlaut/größe.txt", "nädel needle ä");
            Write(root, ".git/config", "needle in git");
            Write(root, ".liveai-temp/hidden.txt", "needle hidden by the mount");
            File.WriteAllBytes(Path.Combine(root, "binary.bin"), [.. "needle"u8, 0, .. "needle"u8]);
            File.WriteAllBytes(Path.Combine(root, "late.bin"), [.. Enumerable.Repeat((byte)'\n', 20000), .. "needle"u8, 0]);
            File.WriteAllBytes(Path.Combine(root, "wide.txt"), [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("first\nneedle wide\n")]);
            Directory.CreateDirectory(Path.Combine(root, "empty/inner"));
            File.CreateSymbolicLink(Path.Combine(root, "out.txt"), outside.Combine("secret.txt"));
            Directory.CreateSymbolicLink(Path.Combine(root, "outer"), outside.Path);
            File.CreateSymbolicLink(Path.Combine(root, "in.txt"), "a.txt");
            Directory.CreateSymbolicLink(Path.Combine(root, "linked"), "src");
            Write(root, "leading/file.txt", "text");
            Write(root, ".gitignore", "skipped/\n*.skip\n");
            Write(root, "skipped/s.txt", "needle in skipped");
            Write(root, "src/s.skip", "needle in a skipped file");
            File.CreateSymbolicLink(Path.Combine(root, "leading/out.txt"), outside.Combine("secret.txt"));
        }

        workspace.Mirror();
    }

    private string Local => local.Combine("workspace");

    public void Dispose()
    {
        workspace.Dispose();
        local.Dispose();
        outside.Dispose();
    }

    public static TheoryData<string, string?> Finds => new()
    {
        { "*", null },
        { "*.cs", null },
        { "src/**/*.cs", null },
        { "?.txt", "" },
        { "*", "src" },
        { "*", ".\\src\\deep" },
        { "*", "linked" },
        { "*", "outer" },
        { "*", "../elsewhere" },
        { "*", "missing" },
        { "*", "a.txt" },
        { "*", "{root}" },
        { "*.cs", "{root}/src" },
        { "{root}/src/*.cs", "{root}/src/" },
        { "*", "/" },
        { "nothing", null }
    };

    public static TheoryData<string, string?, string?, bool> Searches => new()
    {
        { "needle", null, null, false },
        { "NEEDLE", null, null, true },
        { "needle", "src", null, false },
        { "needle", null, "*.cs", false },
        { "needle", null, "src/**", false },
        { "^needle", "{root}/src", null, false },
        { "needle", "outer", null, false },
        { "n.del", "umlaut", null, false },
        { "(", null, null, false },
        { "needle", "missing", null, false },
        { "^$", null, null, false },
        { "nothing like it", null, null, false }
    };

    public static TheoryData<string, string> Copies => new()
    {
        { "a.txt", "copy.txt" },
        { "a.txt", "new/deep/copy.txt" },
        { "{root}/a.txt", "{root}/copy.txt" },
        { "src", "copy" },
        { "empty", "copy" },
        { "linked", "copy" },
        { "leading", "copy" },
        { "a.txt", "b.txt" },
        { "missing", "copy" },
        { "src", "src/deep/copy" },
        { "a.txt", ".git/hooks/x" },
        { "out.txt", "copy.txt" },
        { "a.txt", "outer/copy.txt" },
        { "a.txt", "../copy.txt" },
        { "", "copy" },
        { "a.txt", "b.txt/copy" }
    };

    [Theory]
    [MemberData(nameof(Finds))]
    public async Task Find_GivesTheSameAsHere(string pattern, string? path)
        => await Same((store, root) => operations.Find(store, pattern.Replace("{root}", root), path?.Replace("{root}", root)));

    [Theory]
    [MemberData(nameof(Searches))]
    public async Task Search_GivesTheSameAsHere(string pattern, string? path, string? glob, bool ignoreCase)
        => await Same((store, root) => operations.Search(store, pattern, path?.Replace("{root}", root), glob, ignoreCase));

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("src", false)]
    [InlineData("src", true)]
    [InlineData("skipped", false)]
    public async Task Search_LeavesOutTheSameIgnoredFilesAsHere(string? path, bool includesIgnored)
    {
        await Same((store, _) => operations.Search(store, "skipped", path, null, false, includesIgnored));

        Assert.Equal(includesIgnored || path == "skipped", (await operations.Search(workspace.Store(), "skipped", path, null, false, includesIgnored)).Contains("needle in", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Copies))]
    public async Task Copy_DoesTheSameAsHereAndTouchesNothingHere(string from, string to)
    {
        string before = Tree(workspace.Here);

        await Same((store, root) => operations.Copy(store, from.Replace("{root}", root), to.Replace("{root}", root)));

        Assert.Equal(Tree(Local), Tree(workspace.There));
        Assert.Equal(before, Tree(workspace.Here));
    }

    [Theory]
    [InlineData("")]
    [InlineData("src")]
    [InlineData("{root}/src")]
    [InlineData("missing")]
    [InlineData("outer")]
    public async Task ListingEverything_GivesTheSameAsHere(string path)
        => await Same(async (store, root) => string.Join('\n', (await store.List(path.Replace("{root}", root), true).ToListAsync()).Select(entry => entry.ToString()).Order(StringComparer.Ordinal)));

    [Fact]
    public async Task WithSystemAccess_WhatIsOutsideTheWorkspaceIsDoneHere()
    {
        IStore store = workspace.Store(false);

        Assert.Equal($"{outside.Path}/secret.txt:1:needle outside", await operations.Search(store, "needle", outside.Path));
        await operations.Copy(store, outside.Combine("secret.txt"), "taken.txt");
        Assert.Empty(workspace.Started);
        Assert.Equal("needle outside", File.ReadAllText(Path.Combine(workspace.Here, "taken.txt")));

        await operations.Copy(store, "a.txt", ".git/copy");
        Assert.Equal("Needle\n", File.ReadAllText(Path.Combine(workspace.There, ".git/copy")));
    }

    [Fact]
    public async Task Limits_AreTheSameWithWhatIsHerePutInAtItsPlace()
    {
        foreach (string root in new[] { workspace.There, Local })
        {
            for (int number = 0; number < 1100; number++)
            {
                Write(root, $".a/{number:0000}.md", number < 199 ? "limit" : "none");
                Write(root, $"zz/{number:0000}.md", "limit");
            }
        }

        workspace.Mirror();

        await Same((store, _) => operations.Find(store, "*.md"));
        await Same((store, _) => operations.Search(store, "limit"));
    }

    [Fact]
    public async Task ThePath_IsWhatTheStarterIsAskedToRunIn_WithNothingOfTheAiOnTheCommandLine()
    {
        await operations.Search(workspace.Store(), "needle; touch /tmp/x", "src");

        PromptToolCommand command = Assert.Single(workspace.Started);
        Assert.Equal(new PromptToolCommand { WorkspaceFolder = workspace.Here, WorkingFolder = workspace.Here, Command = workspace.Command }, command);
    }

    [Fact]
    public async Task ASession_UsesTheProgramOfTheEnvironment()
    {
        using TempFolder data = new();
        Prompter prompter = new(data.Combine("data"), environment: new PromptEnvironment { ClaudeCommand = data.Script("claude", string.Empty), ClaudeConfigFolder = data.Path, ToolProcesses = workspace });
        await using IPromptSession without = await prompter.Create(new ClaudeSetup { WorkspacePath = workspace.Here });

        await without.Workspace.Copy("src", "before");
        Assert.Empty(workspace.Started);
        prompter.Reconfigure(prompter.Environment with { FileToolCommand = workspace.Command });
        await using IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = workspace.Here });
        await session.Workspace.Copy("src", "after");

        Assert.Single(workspace.Started);
        Assert.StartsWith("needle in z", await File.ReadAllTextAsync(Path.Combine(workspace.There, "after/z.cs")));
        Assert.False(Directory.Exists(Path.Combine(workspace.Here, "after")));
        List<string> listed = await session.Workspace.ListFiles(string.Empty, true).ToListAsync();
        Assert.Contains("after/deep/a.cs", listed);
        Assert.DoesNotContain("before/z.cs", listed);
    }

    [Fact]
    public async Task AReadOnlySession_MakesNoCopyWhereTheCommandsRunButStillSearchesThere()
    {
        using TempFolder data = new();
        Prompter prompter = new(data.Combine("data"), environment: new PromptEnvironment { ClaudeCommand = data.Script("claude", string.Empty), ClaudeConfigFolder = data.Path, ToolProcesses = workspace, FileToolCommand = workspace.Command });
        await using IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = workspace.Here }, new PromptSessionOptions { IsWorkspaceWriteAllowed = false });

        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => session.Workspace.Copy("src", "after"));
        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => operations.Copy(((PromptSession)session).Files, "src", "after"));

        Assert.Empty(workspace.Started);
        Assert.False(Directory.Exists(Path.Combine(workspace.There, "after")) || Directory.Exists(Path.Combine(workspace.Here, "after")));
        Assert.Contains("needle", await operations.Search(((PromptSession)session).Files, "needle", "src"), StringComparison.Ordinal);
        Assert.Single(workspace.Started);
    }

    [Theory]
    [InlineData("echo nonsense", "did not answer as that program does")]
    [InlineData("echo '{\"name\":\"other\",\"protocol\":1}'; cat >/dev/null", "did not answer as that program does")]
    [InlineData("echo '{\"name\":\"Markwardt.LiveAi.Files\",\"protocol\":1}'; cat >/dev/null", "it speaks version 1 of their protocol, and the library version 3")]
    [InlineData("echo 'no such program' >&2; exit 127", "ended without an answer. It wrote: no such program")]
    [InlineData("yes", "did not answer as that program does")]
    [InlineData("yes | tr -d '\\n'", "answered more than can be taken")]
    [InlineData("{hello}; yes | tr -d '\\n'", "answered more than can be taken")]
    [InlineData("{hello}; echo '{}'", "an answer that makes no sense")]
    [InlineData("{hello}; echo '{\"paths\":[null]}'", "an answer that makes no sense")]
    [InlineData("{hello}; echo '[1]'", "did not answer as that program does")]
    [InlineData("{hello}", "ended without an answer")]
    [InlineData("{hello}; exec sleep 60", "did not answer within 1 seconds")]
    [InlineData("exec sleep 60", "did not answer within 1 seconds")]
    public async Task AProgramThatDoesNotWork_FailsAndSaysWhy(string command, string expected)
    {
        FileProgram program = new(new DiskStore(workspace.Here), command.Replace("{hello}", "echo '{\"name\":\"Markwardt.LiveAi.Files\",\"protocol\":3}'"), () => workspace) { StartLimit = TimeSpan.FromSeconds(1), LookLimit = TimeSpan.FromSeconds(1), AnswerLimit = 100000 };

        IOException exception = await Assert.ThrowsAsync<IOException>(() => program.Find("*", string.Empty, []));

        Assert.Contains(expected, exception.Message);
        Assert.True(exception.Message.Length < 3000);
        Assert.True(workspace.Processes.Single() is { } process && Ended(process));
    }

    [Fact]
    public async Task AProgramThatFloodsItsErrors_StillAnswers()
    {
        workspace.Command = $"head -c 3000000 /dev/zero | tr '\\0' 'e' >&2; {workspace.Command}";

        Assert.Equal("src/deep/a.cs", await operations.Find(workspace.Store(), "a.cs"));
    }

    [Theory]
    [InlineData("../a")]
    [InlineData("/etc/passwd")]
    [InlineData("a/../../b")]
    [InlineData("./a")]
    [InlineData("")]
    public async Task AListedPathThatLeadsOut_IsRefused(string path)
    {
        workspace.Command = $"echo '{{\"name\":\"Markwardt.LiveAi.Files\",\"protocol\":3}}'; echo '{{\"entries\":[{{\"path\":\"{path}\",\"isDirectory\":false}}]}}'; cat >/dev/null";

        IOException exception = await Assert.ThrowsAsync<IOException>(async () => await workspace.Store().List(string.Empty, true).ToListAsync());

        Assert.Contains("makes no sense", exception.Message);
    }

    [Fact]
    public async Task AStarterThatFails_FailsTheTool()
    {
        Mock<IToolProcessStarter> starter = new();
        starter.Setup(mock => mock.Start(It.IsAny<PromptToolCommand>())).Throws(new InvalidOperationException("the machine is off"));
        ElsewhereStore store = new(new DiskStore(workspace.Here), () => "x", () => starter.Object);

        IOException exception = await Assert.ThrowsAsync<IOException>(() => operations.Search(store, "needle"));

        Assert.Contains("could not be started: the machine is off", exception.Message);
    }

    [Fact]
    public async Task Cancelling_EndsTheProgram()
    {
        workspace.Command = "exec sleep 60";
        using CancellationTokenSource cancellation = new(300);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.Search(workspace.Store(), "needle", null, null, false, false, cancellation.Token));

        Assert.True(Ended(workspace.Processes.Single()));
    }

    [Fact]
    public async Task CancellingACopy_LeavesNothingThere()
    {
        Directory.CreateDirectory(Path.Combine(workspace.There, "large"));
        await using (FileStream large = File.Create(Path.Combine(workspace.There, "large/file")))
        {
            large.SetLength(20L * 1024 * 1024 * 1024);
        }

        workspace.Mirror();
        using CancellationTokenSource cancellation = new();
        Task<string> copy = operations.Copy(workspace.Store(), "large", "copy", cancellation.Token);

        while (Directory.GetDirectories(workspace.There, ".liveai-*.tmp").Length == 0)
        {
            Assert.False(copy.IsCompleted);
            await Task.Delay(10);
        }

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => copy);

        Assert.True(Ended(workspace.Processes.Single()));
        Assert.Empty(Directory.GetDirectories(workspace.There, ".liveai-*.tmp"));
        Assert.False(Directory.Exists(Path.Combine(workspace.There, "copy")));
    }

    [Fact]
    public async Task ThePathOfAWorkspaceThatIsALink_IsUnderstoodInBothSpellings()
    {
        string link = local.Combine("link");
        Directory.CreateSymbolicLink(link, workspace.Here);
        ElsewhereStore store = new(new DiskStore(link), () => workspace.Command, () => workspace);

        Assert.Equal($"{link}/src/deep/a.cs", await operations.Find(store, "a.cs", $"{link}/src"));
        Assert.Equal($"{workspace.Here}/src/deep/a.cs", await operations.Find(store, "a.cs", $"{workspace.Here}/src"));
    }

    private async Task Same(Func<IStore, string, Task<string>> work)
    {
        MemoryStore session = new();
        await session.WriteText("notes.txt", "needle in the session");
        await session.WriteText("deep/more.cs", "needle deeper in the session");
        Dictionary<string, IStore> mounts = new() { [".liveai-session"] = session, [".liveai-temp"] = new MemoryStore() };
        string expected = await Outcome(() => work(new MountedStore(new DiskStore(Local), mounts), Local), Local);
        string actual = await Outcome(() => work(workspace.Store(true, mounts), workspace.Here), workspace.Here);

        Assert.Equal(expected, actual);
        Assert.DoesNotContain("READ HERE", actual);
    }

    private async Task<string> Outcome(Func<Task<string>> work, string root)
    {
        try
        {
            return (await work()).Replace(root, "{root}");
        }
        catch (Exception exception)
        {
            return $"{(exception is ArgumentException ? nameof(ArgumentException) : exception.GetType().Name)}: {exception.Message.Replace(root, "{root}")}";
        }
    }

    private bool Ended(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            // Disposed, which the library does after it has ended.
            return true;
        }
    }

    private void Write(string root, string path, string text)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private string Tree(string root)
        => string.Join('\n', new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Select(info => $"{Path.GetRelativePath(root, info.FullName)} {info.LinkTarget} {(info is FileInfo { LinkTarget: null } ? Convert.ToHexString(File.ReadAllBytes(info.FullName)) : string.Empty)}").Order(StringComparer.Ordinal));
}
