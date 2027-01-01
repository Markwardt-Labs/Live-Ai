namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class PromptToolSessionTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly List<string> calls = [];

    public void Dispose()
        => temp.Dispose();

    private string CallTool(string tool, string arguments)
        => $$$"""
        config=''
        prev=''
        for argument in "$@"; do
        if [ "$prev" = '--mcp-config' ]; then config="$(cat "$argument")"; fi
        prev="$argument"
        done
        url=$(printf '%s' "$config" | sed 's/.*"url":"\([^"]*\)".*/\1/')
        curl -s -H "Authorization: Bearer $LIVEAI_TOOLS_TOKEN" -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}' "$url" > "$PWD/tool-result.txt"
        """;

    private IPromptToolService Service(IPromptEngine engine)
        => TestServices.Make(engine, temp.Combine("data"));

    private IPromptEngine Claude(string claude)
        => new ClaudeEngine(temp.Script("claude", $"IFS= read -r line\nprintf '%s\\n' \"$@\" > \"$PWD/args.txt\"\n{claude}\necho '{{\"type\":\"assistant\",\"message\":{{\"content\":[{{\"type\":\"text\",\"text\":\"done\"}}]}}}}'\necho '{{\"type\":\"result\",\"is_error\":false,\"session_id\":\"s\"}}'"), temp.Combine("claude-state"));

    [Fact]
    public async Task ACommandOfTheAi_HasTheVariablesOfTheEnvironment()
    {
        PromptEnvironment environment = new() { CommandVariables = new Dictionary<string, string?> { ["LIVEAI_TEST_GIVEN"] = "given", ["CLAUDE_CONFIG_DIR"] = null } };
        IPromptSession session = temp.Track(await Service(Claude(CallTool("shell", """{"command":"echo $LIVEAI_TEST_GIVEN > variables.txt"}"""))).Create(TestModels.Options with { Environment = environment }));
        session.Configuration.IsShellAllowed = true;

        await session.Request("work");

        Assert.Equal("given\n", await File.ReadAllTextAsync(Path.Combine(session.WorkspacePath, "variables.txt")));
    }

    private PromptTool Echo()
        => PromptTool.Create<Details, string>("echo", "Echoes the note.", (input, _) =>
        {
            lock (calls)
            {
                calls.Add(input.Note);
            }

            return Task.FromResult($"echo: {input.Note}");
        });

    [Fact]
    public async Task Ask_LetsTheToolReachTheCallersFunctionWithTheSecretItWasGiven()
    {
        await using IPromptSession session = temp.Track(await Service(Claude(CallTool("echo", """{"note":"from the tool"}"""))).Create(TestModels.Options));
        session.Transient.Tools.Add(Echo());

        Assert.Equal("done", await session.Request("use it"));

        Assert.Equal(["from the tool"], calls);
        Assert.Contains("echo: from the tool", await File.ReadAllTextAsync(temp.Combine("tool-result.txt")));
        string[] arguments = await File.ReadAllLinesAsync(temp.Combine("args.txt"));
        Assert.Contains("mcp__liveai__echo", arguments[Array.IndexOf(arguments, "--allowedTools") + 1].Split(','));
        Assert.DoesNotContain(arguments, argument => argument.Contains(Environment.GetEnvironmentVariable("LIVEAI_TOOLS_TOKEN") ?? "none-set"));
    }

    [Fact]
    public async Task Ask_AfterTheSessionIsDisposed_TheToolIsNoLongerReachable()
    {
        IPromptSession session = temp.Track(await Service(Claude("")).Create(TestModels.Options));
        session.Transient.Tools.Add(Echo());
        await session.Request("use it");
        string[] arguments = await File.ReadAllLinesAsync(temp.Combine("args.txt"));
        string url = JsonDocument.Parse(await File.ReadAllTextAsync(arguments[Array.IndexOf(arguments, "--mcp-config") + 1])).RootElement.GetProperty("mcpServers").GetProperty("liveai").GetProperty("url").GetString()!;

        await session.DisposeAsync();

        using HttpClient client = new();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.PostAsync(url, new StringContent("{}")));
    }

    [Fact]
    public async Task DisposeAsync_DoesNotWaitForAToolThatIgnoresItsToken()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string> never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IPromptSession session = temp.Track(await Service(Claude(CallTool("stuck", """{"note":"x"}"""))).Create(TestModels.Options));
        session.Transient.Tools.Add(PromptTool.Create<Details, string>("stuck", "Never ends.", (_, _) =>
        {
            started.TrySetResult();
            return never.Task;
        }));
        Task<string> request = session.Request("use it");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));

        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => request.WaitAsync(TimeSpan.FromSeconds(30)));
        never.SetResult(string.Empty);
    }

    [Fact]
    public async Task Finish_DoesNotWaitForABackgroundTaskAndEndsIt()
    {
        IPromptSession session = temp.Track(await Service(Claude(CallTool("shell", """{"command":"sleep 300","background":true}"""))).Create(TestModels.Options));
        session.Configuration.IsShellAllowed = true;
        session.Configuration.IsTaskFollowUpAllowed = true;
        List<PromptTaskEvent> ended = [];
        session.Watch(happened => ended.AddRange(happened is PromptTaskEvent task ? [task] : []));
        Assert.Equal("done", await session.Request("use it"));
        Assert.Empty(ended);

        await session.Finish().WaitAsync(TimeSpan.FromSeconds(30));

        for (int attempt = 0; attempt < 500 && ended.Count == 0; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(PromptTaskOutcome.Stopped, Assert.Single(ended).Outcome);
    }

    private string Call(string tool, string arguments, string output)
        => $$$"""
        curl -s -H "Authorization: Bearer $LIVEAI_TOOLS_TOKEN" -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}' "$url" > "$PWD/{{{output}}}"
        """;

    private string Library(params string[] calls)
        => string.Join("\n", ["config=''", "prev=''", "for argument in \"$@\"; do", "if [ \"$prev\" = '--mcp-config' ]; then config=\"$(cat \"$argument\")\"; fi", "prev=\"$argument\"", "done", "url=$(printf '%s' \"$config\" | sed 's/.*\"url\":\"\\([^\"]*\\)\".*/\\1/')", .. calls]);

    private async Task<IPromptSession> Session(string script, string? workspace = null)
    {
        if (workspace is not null)
        {
            Directory.CreateDirectory(workspace);
        }

        return temp.Track(await Service(Claude(script)).Create(workspace is null ? TestModels.Options : TestModels.With(workspacePath: workspace)));
    }

    [Fact]
    public async Task Ask_GivesTheAiOnlyTheLibraryFileToolsAndNoNativeOnes()
    {
        await using IPromptSession session = await Session(string.Empty);

        await session.Request("work");

        string[] arguments = await File.ReadAllLinesAsync(temp.Combine("args.txt"));
        Assert.Equal(string.Empty, arguments[Array.IndexOf(arguments, "--tools") + 1]);
        Assert.Contains("--strict-mcp-config", arguments);
        Assert.DoesNotContain("--dangerously-skip-permissions", arguments);
        Assert.Equal("mcp__liveai__list_directory,mcp__liveai__find_files,mcp__liveai__search_files,mcp__liveai__read_file,mcp__liveai__write_file,mcp__liveai__edit_file,mcp__liveai__delete_file,mcp__liveai__move_file,mcp__liveai__copy_file,mcp__liveai__diff_files,mcp__liveai__view_image,mcp__liveai__current_time,mcp__liveai__tool_search,mcp__liveai__delegate,mcp__liveai__task_wait,mcp__liveai__task_output,mcp__liveai__task_stop,mcp__liveai__respond", arguments[Array.IndexOf(arguments, "--allowedTools") + 1]);
        string guidance = await File.ReadAllTextAsync(arguments[Array.IndexOf(arguments, "--append-system-prompt-file") + 1]);
        Assert.Contains("file tools of the MCP server named liveai", guidance);
        Assert.Contains("unless it starts with .liveai-session", guidance);
    }

    [Fact]
    public async Task Ask_WithTheCallersTools_OffersThemBesideTheFileTools()
    {
        await using IPromptSession session = await Session(string.Empty);
        session.Transient.Tools.Add(Echo());

        await session.Request("work");

        string[] arguments = await File.ReadAllLinesAsync(temp.Combine("args.txt"));
        Assert.Equal("mcp__liveai__list_directory,mcp__liveai__find_files,mcp__liveai__search_files,mcp__liveai__read_file,mcp__liveai__write_file,mcp__liveai__edit_file,mcp__liveai__delete_file,mcp__liveai__move_file,mcp__liveai__copy_file,mcp__liveai__diff_files,mcp__liveai__view_image,mcp__liveai__current_time,mcp__liveai__tool_search,mcp__liveai__delegate,mcp__liveai__task_wait,mcp__liveai__task_output,mcp__liveai__task_stop,mcp__liveai__echo,mcp__liveai__respond", arguments[Array.IndexOf(arguments, "--allowedTools") + 1]);
    }

    [Fact]
    public async Task Ask_LetsTheAiWriteAndReadFilesOfTheWorkspaceThroughTheLibraryToolsAndKeepsItInsideIt()
    {
        string script = Library(
            Call("write_file", """{"path":"notes/hello.txt","content":"hi there"}""", "write.txt"),
            Call("read_file", """{"path":"notes/hello.txt"}""", "read.txt"),
            Call("edit_file", """{"path":"notes/hello.txt","old_string":"hi","new_string":"hello"}""", "edit.txt"),
            Call("read_file", """{"path":"/etc/hostname"}""", "outside.txt"),
            Call("write_file", """{"path":"../loose.txt","content":"x"}""", "loose-result.txt"),
            Call("list_directory", "{}", "list.txt"));
        await using IPromptSession session = await Session(script, temp.Combine("work"));

        await session.Request("work");

        Assert.Equal("hello there", await File.ReadAllTextAsync(temp.Combine("work/notes/hello.txt")));
        Assert.Contains("1\\thi there", await File.ReadAllTextAsync(temp.Combine("read.txt")));
        Assert.Contains("Edited notes/hello.txt", await File.ReadAllTextAsync(temp.Combine("edit.txt")));
        Assert.Contains("\"isError\":true", await File.ReadAllTextAsync(temp.Combine("outside.txt")));
        Assert.Contains("\"isError\":true", await File.ReadAllTextAsync(temp.Combine("loose-result.txt")));
        Assert.False(File.Exists(temp.Combine("loose.txt")));
        string listing = await File.ReadAllTextAsync(temp.Combine("list.txt"));
        Assert.Contains("notes/", listing);
        Assert.Contains(".liveai-session/", listing);
    }

    [Fact]
    public async Task Ask_LetsTheAiWorkInTheCacheAndTheCallerReadsTheResultAndNothingReachesTheDisk()
    {
        string script = Library(Call("read_file", """{"path":".liveai-session/a.txt"}""", "read.txt"), Call("write_file", """{"path":".liveai-session/out/b.txt","content":"made by the AI"}""", "write.txt"));
        await using IPromptSession session = await Session(script);
        await session.Workspace.WriteText(".liveai-session/a.txt", "from the caller");

        await session.Request("work");

        Assert.Contains("from the caller", await File.ReadAllTextAsync(temp.Combine("read.txt")));
        Assert.Equal("made by the AI", await session.Workspace.ReadText(".liveai-session/out/b.txt"));
        Assert.False(File.Exists(temp.Combine("out/b.txt")));
    }

    [Fact]
    public async Task Ask_WithAWorkspace_LetsTheAiCopyBetweenItAndTheCache()
    {
        Directory.CreateDirectory(temp.Combine("work"));
        await File.WriteAllTextAsync(temp.Combine("work/guide.md"), "the guide");
        string script = Library(
            Call("copy_file", """{"from":"guide.md","to":".liveai-session/guide-copy.md"}""", "copy.txt"),
            Call("move_file", """{"from":".liveai-session/guide-copy.md","to":"moved.md"}""", "move.txt"));
        await using IPromptSession session = await Session(script, temp.Combine("work"));

        await session.Request("work");

        Assert.Equal("the guide", await File.ReadAllTextAsync(temp.Combine("work/moved.md")));
        Assert.Empty(await session.Workspace.List(".liveai-session").ToListAsync());
    }

    [Fact]
    public async Task Ask_TheAiCannotDeleteOrRenameTheCacheFolderItself()
    {
        string script = Library(
            Call("delete_file", """{"path":".liveai-session"}""", "delete1.txt"),
            Call("delete_file", """{"path":".liveai-session/."}""", "delete2.txt"),
            Call("delete_file", """{"path":".liveai-session/"}""", "delete3.txt"),
            Call("move_file", """{"from":".liveai-session","to":"renamed"}""", "move1.txt"),
            Call("move_file", """{"from":".liveai-session/.","to":"cache2"}""", "move2.txt"),
            Call("write_file", """{"path":".liveai-session/.","content":"x"}""", "write.txt"),
            Call("list_directory", "{}", "list.txt"));
        await using IPromptSession session = await Session(script);
        await session.Workspace.WriteText(".liveai-session/keep.txt", "kept");

        await session.Request("work");

        foreach (string result in new[] { "delete1", "delete2", "delete3", "move1", "move2", "write" })
        {
            Assert.Contains("\"isError\":true", await File.ReadAllTextAsync(temp.Combine($"{result}.txt")));
        }

        Assert.Equal("kept", await session.Workspace.ReadText(".liveai-session/keep.txt"));
        Assert.Contains(".liveai-session/", await File.ReadAllTextAsync(temp.Combine("list.txt")));
    }

    [Fact]
    public async Task Ask_TheAiWritesInItsSessionStorageAndTemporaryFolder_AndBothAreGoneWhenTheSessionEnds()
    {
        Directory.CreateDirectory(temp.Combine("work"));
        string script = Library(
            Call("write_file", """{"path":".liveai-session/s.txt","content":"kept"}""", "w1.txt"),
            Call("write_file", """{"path":".liveai-temp/b.txt","content":"timed"}""", "w2.txt"));
        IPromptSession session = await Session(script, temp.Combine("work"));
        session.Configuration.Storage = new PromptStorageSettings { MemoryLimit = 0 };

        await session.Request("work");

        string folder = temp.Combine($"data/{session.Id}");
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "session"), "*.bin"));
        Assert.Equal("kept", await session.Workspace.ReadText(".liveai-session/s.txt"));
        Assert.Equal("timed", await File.ReadAllTextAsync(Path.Combine(folder, "temp/b.txt")));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("work")));

        await session.DisposeAsync();

        Assert.False(Directory.Exists(folder));
        Assert.Empty(await session.Workspace.List(".liveai-temp", true).ToListAsync());
    }

    [Fact]
    public async Task Ask_AfterACommandRemovesTheTemporaryFolder_TheNextCommandFindsItAgain()
    {
        string script = Library(
            Call("shell", """{"command":"echo a > \"$LIVEAI_TEMP/first\"; rm -rf \"$LIVEAI_TEMP\"; test ! -e \"$LIVEAI_TEMP\" && echo removed"}""", "c1.txt"),
            Call("shell", """{"command":"test -d \"$LIVEAI_TEMP\" && echo found again; echo b > \"$LIVEAI_TEMP/second\""}""", "c2.txt"),
            Call("read_file", """{"path":".liveai-temp/second"}""", "read.txt"));
        IPromptSession session = await Session(script, temp.Combine("work"));
        session.Configuration.IsShellAllowed = true;

        await session.Request("work");

        Assert.Contains("removed", await File.ReadAllTextAsync(temp.Combine("c1.txt")));
        Assert.Contains("found again", await File.ReadAllTextAsync(temp.Combine("c2.txt")));
        Assert.Contains("1\\tb", await File.ReadAllTextAsync(temp.Combine("read.txt")));
    }

    [Fact]
    public async Task Ask_ASessionThatDownloadsAndRunsCommands_LeavesNothingInTheWorkspace()
    {
        (HttpListener listener, string url) = LocalListener.Start();
        using HttpListener server = listener;
        string address = $"{url}/";
        Task serving = Task.Run(async () =>
        {
            HttpListenerContext context = await server.GetContextAsync();
            await context.Response.OutputStream.WriteAsync("payload"u8.ToArray());
            context.Response.Close();
        });
        string script = Library(
            Call("download_url", $$"""{"url":"{{address}}data.bin"}""", "download.txt"),
            Call("shell", """{"command":"cat \"$LIVEAI_TEMP/downloads/data.bin\"; echo made > \"$LIVEAI_TEMP/made\""}""", "command.txt"),
            Call("shell", """{"command":"echo background >> \"$LIVEAI_TEMP/made\"","background":true}""", "background.txt"),
            Call("task_wait", """{"timeout_seconds":30}""", "wait.txt"));
        IPromptSession session = await Session(script, temp.Combine("work"));
        session.Configuration.IsShellAllowed = true;
        session.Configuration.IsWebAllowed = true;

        await session.Request("work");
        await serving;

        Assert.Contains("Saved .liveai-temp/downloads/data.bin", await File.ReadAllTextAsync(temp.Combine("download.txt")));
        Assert.Contains("payload", await File.ReadAllTextAsync(temp.Combine("command.txt")));
        Assert.Equal("made\nbackground\n", await session.Workspace.ReadText(".liveai-temp/made"));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("work")));
        await session.DisposeAsync();
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("work")));
    }

    [Fact]
    public async Task Ask_AFolderOfTheNameOfTheTemporaryFolderInTheWorkspace_IsLeftAsItIs()
    {
        Directory.CreateDirectory(temp.Combine("work/.liveai-temp"));
        await File.WriteAllTextAsync(temp.Combine("work/.liveai-temp/theirs.txt"), "mine");
        string script = Library(Call("write_file", """{"path":".liveai-temp/b.txt","content":"timed"}""", "w1.txt"));
        IPromptSession session = await Session(script, temp.Combine("work"));

        await session.Request("work");
        await session.DisposeAsync();

        Assert.Equal(["theirs.txt"], Directory.GetFileSystemEntries(temp.Combine("work/.liveai-temp")).Select(Path.GetFileName));
        Assert.Equal("mine", await File.ReadAllTextAsync(temp.Combine("work/.liveai-temp/theirs.txt")));
    }
}
