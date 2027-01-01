namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class EngineFilesTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    private string Write(string relative, params string[] lines)
    {
        string path = temp.Combine(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public async Task Claude_ReadsAMessageGivenWhileTheAiWorkedAsInput()
    {
        Write("projects/-p/abc.jsonl",
            """{"type":"user","timestamp":"2026-01-02T03:04:05.000Z","message":{"role":"user","content":"start"}}""",
            """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"working"}]}}""",
            """{"type":"attachment","isSidechain":false,"timestamp":"2026-01-02T03:05:00.000Z","attachment":{"type":"queued_command","prompt":"one more thing","commandMode":"prompt","timestamp":"2026-01-02T03:04:59.000Z"}}""",
            """{"type":"attachment","attachment":{"type":"queued_command","prompt":"  "}}""",
            """{"type":"attachment","isSidechain":true,"attachment":{"type":"queued_command","prompt":"inner"}}""",
            """{"type":"attachment","attachment":{"type":"date","content":"x"}}""",
            """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"done"}]}}""");

        List<PromptHistoryEntry> newest = await new ClaudeEngine("claude", temp.Path).ReadHistory("abc").ToListAsync();
        List<PromptHistoryEntry> entries = [.. newest.AsEnumerable().Reverse()];

        Assert.Equal([typeof(PromptInputEvent), typeof(PromptMessageEvent), typeof(PromptInputEvent), typeof(PromptMessageEvent)], entries.Select(entry => entry.Event.GetType()));
        Assert.Equal(["start", "working", "one more thing", "done"], entries.Select(entry => entry.Text));
        Assert.Equal(DateTimeOffset.Parse("2026-01-02T03:04:59Z"), entries[2].Time);
    }

    [Fact]
    public async Task Claude_ReadsTheHistoryWithPromptsRepliesAndToolsAndSkipsTheRest()
    {
        Write("projects/-p/abc.jsonl",
            """{"type":"queue-operation","operation":"enqueue"}""",
            """{"type":"user","timestamp":"2026-01-02T03:04:05.000Z","message":{"role":"user","content":"hello"}}""",
            """{"type":"user","isMeta":true,"message":{"role":"user","content":"meta"}}""",
            """{"type":"assistant","message":{"role":"assistant","content":[{"type":"thinking","thinking":"hmm"},{"type":"text","text":"hi"},{"type":"tool_use","id":"t1","name":"mcp__liveai__read_file","input":{"path":"a"}}]}}""",
            """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"t1","content":[{"type":"text","text":"file text"}]}]}}""",
            """{"type":"assistant","isSidechain":true,"message":{"role":"assistant","content":[{"type":"text","text":"inner"}]}}""",
            """{"type":"user","message":{"role":"user","content":[{"type":"image","source":{}},{"type":"text","text":"look"}]}}""",
            "not json at all",
            """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"  "}]}}""");

        List<PromptHistoryEntry> newest = await new ClaudeEngine("claude", temp.Path).ReadHistory("abc").ToListAsync();
        List<PromptHistoryEntry> entries = [.. newest.AsEnumerable().Reverse()];

        Assert.Equal([typeof(PromptInputEvent), typeof(PromptMessageEvent), typeof(PromptToolCallEvent), typeof(PromptToolResultEvent), typeof(PromptInputEvent), typeof(PromptInputEvent)], entries.Select(entry => entry.Event.GetType()));
        Assert.Equal(["hello", "hi", """{"path":"a"}""", "file text", "[image]", "look"], entries.Select(entry => entry.Text));
        PromptToolCallEvent call = Assert.IsType<PromptToolCallEvent>(entries[2].Event);
        Assert.Equal("read_file", call.Name);
        Assert.False(string.IsNullOrEmpty(call.Id));
        Assert.Equal(call.Id, Assert.IsType<PromptToolResultEvent>(entries[3].Event).Id);
        Assert.Equal(DateTimeOffset.Parse("2026-01-02T03:04:05Z"), entries[0].Time);
        Assert.Null(entries[1].Time);
    }

    [Fact]
    public async Task Codex_ReadsASearchOfItsOwnAsTheSearchOfEveryProvider()
    {
        Write("sessions/2026/01/02/rollout-2026-01-02T03-04-05-abc.jsonl",
            """{"type":"event_msg","payload":{"type":"web_search_end","call_id":"ws_1","query":"dotnet release","action":{"type":"search","query":"dotnet release"}}}""",
            """{"type":"response_item","payload":{"type":"web_search_call","id":"ws_1","status":"completed"}}""");

        List<PromptHistoryEntry> entries = await new CodexEngine("codex", temp.Path).ReadHistory("abc").ToListAsync();

        Assert.Equal<PromptEvent>(
        [
            new PromptToolResultEvent { Id = "ws_1", Output = "dotnet release", IsError = false },
            new PromptToolCallEvent { Id = "ws_1", Server = "liveai", Name = "search_web", Input = JsonElement.Parse("""{"query":"dotnet release"}""") }
        ], entries.Select(entry => entry.Event));
    }

    [Fact]
    public async Task Claude_ReadsANoteToTheUserAsAMessageAndLeavesOtherThinkingOut()
    {
        string Line(string id, string block)
            => $$$"""{"type":"assistant","message":{"id":"{{{id}}}","role":"assistant","content":[{{{block}}}]}}""";
        string Thinking(string text)
            => $$$"""{"type":"thinking","thinking":"{{{text}}}","signature":"s"}""";
        string call = """{"type":"tool_use","id":"t","name":"mcp__liveai__read_file","input":{}}""";
        Write("projects/-p/abc.jsonl",
            Line("m1", Thinking("reasoning")),
            """{"type":"attachment","attachment":{"type":"other"}}""",
            Line("m1", Thinking("I will look.")),
            Line("m1", call),
            Line("m2", Thinking("alone")),
            Line("m2", call),
            Line("m3", Thinking("first")),
            Line("m3", Thinking("before text")),
            Line("m3", """{"type":"text","text":"done"}"""),
            Line("m4", Thinking("another message")),
            Line("m5", Thinking("no thinking before me")),
            Line("m5", call));

        List<PromptHistoryEntry> entries = await new ClaudeEngine("claude", temp.Path).ReadHistory("abc").ToListAsync();

        Assert.Equal(["I will look.", "done"], entries.AsEnumerable().Reverse().Select(entry => entry.Event).OfType<PromptMessageEvent>().Select(message => message.Text));
        Assert.Equal([typeof(PromptMessageEvent), typeof(PromptToolCallEvent), typeof(PromptToolCallEvent), typeof(PromptMessageEvent), typeof(PromptToolCallEvent)], entries.AsEnumerable().Reverse().Select(entry => entry.Event.GetType()));
        Assert.Equal(entries.Count, entries.Select(entry => entry.Point).Distinct().Count());
    }

    [Fact]
    public async Task Claude_History_IsReadNewestFirstWithThePositionOfEachRecord()
    {
        string first = """{"type":"user","message":{"role":"user","content":"one"}}""";
        string second = """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"two"},{"type":"tool_use","id":"t","name":"x","input":{}}]}}""";
        string third = """{"type":"user","message":{"role":"user","content":"three"}}""";
        Write("projects/-p/abc.jsonl", first, second, third);

        List<PromptHistoryEntry> entries = await new ClaudeEngine("claude", temp.Path).ReadHistory("abc").ToListAsync();

        Assert.Equal(["three", "{}", "two", "one"], entries.Select(entry => entry.Text));
        Assert.Equal([0, 1, 0, 0], entries.Select(entry => entry.Point.Index));
        Assert.Equal([first.Length + second.Length + 2, first.Length + 1, first.Length + 1, 0], entries.Select(entry => entry.Point.Position));
    }

    [Fact]
    public async Task Claude_History_IsReadLazilyFromTheEnd()
    {
        string path = Write("projects/-p/abc.jsonl", Enumerable.Range(0, 5000).Select(number => $$$"""{"type":"user","message":{"role":"user","content":"line {{{number}}} {{{new string('x', 50)}}}"}}""").ToArray());

        PromptHistoryEntry newest = await new ClaudeEngine("claude", temp.Path).ReadHistory("abc").FirstAsync();

        Assert.StartsWith("line 4999 ", newest.Text);
        using FileStream stream = File.OpenRead(path);
        stream.Seek(newest.Point.Position, SeekOrigin.Begin);
        Assert.StartsWith("{\"type\":\"user\"", new StreamReader(stream).ReadLine());
    }

    [Fact]
    public async Task Claude_WithoutAStoredConversation_HasAnEmptyHistory()
    {
        Assert.Empty(await new ClaudeEngine("claude", temp.Path).ReadHistory("abc").ToListAsync());
        Assert.Empty(await new ClaudeEngine("claude", temp.Combine("missing")).ReadHistory("abc").ToListAsync());
    }

    [Fact]
    public async Task Codex_ReadsTheHistoryWithPromptsRepliesAndMcpToolCalls()
    {
        Write("sessions/2026/01/01/rollout-2026-01-01T00-00-00-abc.jsonl",
            """{"timestamp":"2026-01-02T03:04:05Z","type":"session_meta","payload":{"id":"abc","session_id":"abc"}}""",
            """{"timestamp":"2026-01-02T03:04:06Z","type":"event_msg","payload":{"type":"user_message","message":"hello"}}""",
            """{"type":"response_item","payload":{"type":"message","role":"user","content":[]}}""",
            """{"type":"event_msg","payload":{"type":"agent_message","message":"hi"}}""",
            """{"type":"event_msg","payload":{"type":"mcp_tool_call_end","invocation":{"server":"liveai","tool":"read_file","arguments":{"path":"a"}},"result":{"Ok":{"content":[{"type":"text","text":"file"},{"type":"text","text":"text"}],"isError":false}}}}""",
            """{"type":"event_msg","payload":{"type":"mcp_tool_call_end","invocation":{"server":"liveai","tool":"shell"},"result":{"Err":"boom"}}}""",
            "{broken",
            """{"type":"event_msg","payload":{"type":"token_count"}}""");

        List<PromptHistoryEntry> newest = await new CodexEngine("codex", temp.Path).ReadHistory("abc").ToListAsync();
        List<PromptHistoryEntry> entries = [.. newest.AsEnumerable().Reverse()];

        Assert.Equal([typeof(PromptInputEvent), typeof(PromptMessageEvent), typeof(PromptToolCallEvent), typeof(PromptToolResultEvent), typeof(PromptToolCallEvent), typeof(PromptToolResultEvent)], entries.Select(entry => entry.Event.GetType()));
        Assert.Equal(["hello", "hi", """{"path":"a"}""", "file\ntext", "{}", "boom"], entries.Select(entry => entry.Text));
        Assert.Equal(["read_file", "shell"], entries.Where(entry => entry.Event.GetType() == typeof(PromptToolCallEvent)).Select(entry => ((PromptToolCallEvent)entry.Event).Name));
        Assert.Equal(DateTimeOffset.Parse("2026-01-02T03:04:06Z"), entries[0].Time);
    }

    [Fact]
    public async Task Codex_WithoutAStoredConversation_HasAnEmptyHistory()
        => Assert.Empty(await new CodexEngine("codex", temp.Path).ReadHistory("abc").ToListAsync());

    private PromptSessionRecord Record(string? aiSessionId = null, string? forkedFrom = null, string? forkedAt = null)
        => new() { LastLoaded = TestModels.Loaded, Id = Guid.NewGuid(), Engine = new ClaudeEngine(), WorkingFolder = temp.Path, AiSessionId = aiSessionId, ForkedFrom = forkedFrom, ForkedAt = forkedAt };

    private string[] Codex(params string[] turns)
        => [.. new[] { """{"type":"session_meta","payload":{"id":"abc"}}""" }.Concat(turns.SelectMany((turn, index) => new[]
        {
            $$$"""{"type":"event_msg","payload":{"type":"task_started","turn_id":"{{{turn}}}"}}""",
            $$$"""{"type":"event_msg","payload":{"type":"user_message","message":"prompt {{{index}}}"}}""",
            $$$"""{"type":"event_msg","payload":{"type":"agent_message","message":"answer {{{index}}}"}}""",
            $$$"""{"type":"event_msg","payload":{"type":"task_complete","turn_id":"{{{turn}}}"}}"""
        }))];

    [Fact]
    public async Task Codex_BranchAsksTheAppServerToForkTheThreadAndReportsTheNewOne()
    {
        FakeCodex fake = new(temp);
        CodexEngine engine = new(fake.Script(), temp.Path);

        PromptBranch branch = await engine.Branch(Record("abc").ToStart("key", null, null), null);

        Assert.Equal(new PromptBranch { AiSessionId = "codex-fork-1" }, branch);
        JsonElement fork = Assert.Single(await fake.Parameters("thread/fork"));
        Assert.Equal("abc", fork.GetProperty("threadId").GetString());
        Assert.False(fork.TryGetProperty("lastTurnId", out JsonElement _));
        Assert.Equal("key", await File.ReadAllTextAsync(temp.Combine("codex-key.txt")));
        Assert.Equal(["app-server"], await File.ReadAllLinesAsync(temp.Combine("codex-args.txt")));
    }

    [Fact]
    public async Task Codex_BranchAtAnEntry_ForksThroughTheTurnThatEntryBelongsTo()
    {
        FakeCodex fake = new(temp);
        string source = Write("sessions/2026/01/01/rollout-2026-01-01T00-00-00-abc.jsonl", Codex("turn-a", "turn-b", "turn-c"));
        CodexEngine engine = new(fake.Script(), temp.Path);
        List<PromptHistoryEntry> history = await engine.ReadHistory("abc").ToListAsync();
        PromptHistoryEntry answer = history.Single(entry => entry.Text == "answer 1");
        PromptHistoryEntry prompt = history.Single(entry => entry.Text == "prompt 0");

        await engine.Branch(Record("abc").ToStart(null, null, null), answer.Point);
        await engine.Branch(Record("abc").ToStart(null, null, null), prompt.Point);

        Assert.True(File.Exists(source));
        Assert.Equal(["turn-b", "turn-a"], (await fake.Parameters("thread/fork")).Select(request => request.GetProperty("lastTurnId").GetString()));
    }

    [Fact]
    public async Task Codex_BranchOfASessionWithoutAThread_HasNothingToBranch()
        => Assert.Equal(new PromptBranch(), await new CodexEngine(new FakeCodex(temp).Script(), temp.Path).Branch(Record().ToStart(null, null, null), null));

    [Fact]
    public async Task Codex_BranchAtAnEntryOfAMissingOrTurnlessConversation_Fails()
    {
        CodexEngine engine = new(new FakeCodex(temp).Script(), temp.Path);
        Write("sessions/2026/01/01/rollout-2026-01-01T00-00-00-bare.jsonl", """{"type":"session_meta","payload":{"id":"bare"}}""", """{"type":"event_msg","payload":{"type":"user_message","message":"hi"}}""");
        PromptHistoryEntry entry = new() { Event = new PromptInputEvent { Text = "hi" }, Point = default };

        await Assert.ThrowsAsync<PromptException>(() => engine.Branch(Record("missing").ToStart(null, null, null), entry.Point));
        await Assert.ThrowsAsync<PromptException>(() => engine.Branch(Record("bare").ToStart(null, null, null), entry.Point));
    }

    [Fact]
    public async Task Codex_BranchWhenTheAppServerRefusesOrStops_Fails()
    {
        CodexEngine refusing = new(temp.Script("refuse", "while IFS= read -r line; do case \"$line\" in *thread/fork*) echo '{\"id\":2,\"error\":{\"message\":\"no such thread\"}}';; esac; done"), temp.Path);
        CodexEngine stopping = new(temp.Script("stop", "exit 0"), temp.Path);

        PromptException refused = await Assert.ThrowsAsync<PromptException>(() => refusing.Branch(Record("abc").ToStart(null, null, null), null));
        PromptException stopped = await Assert.ThrowsAsync<PromptException>(() => stopping.Branch(Record("abc").ToStart(null, null, null), null));

        Assert.Equal("no such thread", refused.Message);
        Assert.Contains("stopped", stopped.Message);
    }

    private string TranscriptLine(string type, string uuid, string content, string extra = "")
        => $$$"""{"type":"{{{type}}}","uuid":"{{{uuid}}}","message":{"role":"{{{type}}}","content":{{{content}}}}{{{extra}}}}""";

    private async Task<(ClaudeEngine Provider, List<PromptHistoryEntry> History)> Claude(params string[] lines)
    {
        Write("projects/-work/abc.jsonl", lines);
        ClaudeEngine engine = new("claude", temp.Path);
        return (engine, await engine.ReadHistory("abc").ToListAsync());
    }

    [Fact]
    public async Task Claude_BranchAtAnEntry_ResumesAtTheLastAnswerOfTheTurnThatEntryBelongsTo()
    {
        (ClaudeEngine engine, List<PromptHistoryEntry> history) = await Claude(
            TranscriptLine("user", "u1", "\"first\""),
            TranscriptLine("assistant", "a1", """[{"type":"tool_use","id":"t1","name":"x","input":{}}]"""),
            TranscriptLine("user", "r1", """[{"type":"tool_result","tool_use_id":"t1","content":"ok"}]"""),
            TranscriptLine("assistant", "a2", """[{"type":"text","text":"done one"}]"""),
            TranscriptLine("user", "u2", "\"second\""),
            TranscriptLine("assistant", "a3", """[{"type":"text","text":"done two"}]"""));

        PromptBranch fromPrompt = await engine.Branch(Record("abc").ToStart(null, null, null), history.Single(entry => entry.Text == "first").Point);
        PromptBranch fromAnswer = await engine.Branch(Record("abc").ToStart(null, null, null), history.Single(entry => entry.Text == "done one").Point);
        PromptBranch fromLast = await engine.Branch(Record("abc").ToStart(null, null, null), history.Single(entry => entry.Text == "second").Point);

        Assert.Equal(new PromptBranch { ForkedFrom = "abc", ForkedAt = "a2" }, fromPrompt);
        Assert.Equal(new PromptBranch { ForkedFrom = "abc", ForkedAt = "a2" }, fromAnswer);
        Assert.Equal(new PromptBranch { ForkedFrom = "abc", ForkedAt = "a3" }, fromLast);
    }

    [Fact]
    public async Task Claude_BranchAtAnEntryFromBeforeACompaction_IsRefused()
    {
        (ClaudeEngine engine, List<PromptHistoryEntry> history) = await Claude(
            TranscriptLine("user", "u1", "\"before\""),
            TranscriptLine("assistant", "a1", """[{"type":"text","text":"old"}]"""),
            """{"type":"system","subtype":"compact_boundary","uuid":"boundary"}""",
            TranscriptLine("user", "u2", "\"after\""),
            TranscriptLine("assistant", "a2", """[{"type":"text","text":"new"}]"""));

        PromptException refused = await Assert.ThrowsAsync<PromptException>(() => engine.Branch(Record("abc").ToStart(null, null, null), history.Single(entry => entry.Text == "before").Point));
        PromptBranch allowed = await engine.Branch(Record("abc").ToStart(null, null, null), history.Single(entry => entry.Text == "after").Point);

        Assert.Contains("compacted", refused.Message);
        Assert.Equal("a2", allowed.ForkedAt);
    }

    [Fact]
    public async Task Claude_BranchAtAnEntryOfATurnWithoutAnAnswerOrOfAMissingConversation_Fails()
    {
        (ClaudeEngine engine, List<PromptHistoryEntry> history) = await Claude(TranscriptLine("user", "u1", "\"asked\""));

        await Assert.ThrowsAsync<PromptException>(() => engine.Branch(Record("abc").ToStart(null, null, null), history.Single().Point));
        await Assert.ThrowsAsync<PromptException>(() => engine.Branch(Record("missing").ToStart(null, null, null), history.Single().Point));
    }

    [Fact]
    public async Task Claude_DeleteSession_RemovesTheConversationItsExtrasAndTheProjectFolderWhenEmpty()
    {
        Write("projects/-alone/abc.jsonl", "{}");
        Write("projects/-alone/abc/subagents/one.jsonl", "{}");
        Write("projects/-shared/xyz.jsonl", "{}");
        Write("projects/-shared/other.jsonl", "{}");
        ClaudeEngine engine = new("claude", temp.Path);

        await engine.DeleteSession("abc");
        await engine.DeleteSession("xyz");

        Assert.False(Directory.Exists(temp.Combine("projects/-alone")));
        Assert.False(File.Exists(temp.Combine("projects/-shared/xyz.jsonl")));
        Assert.True(File.Exists(temp.Combine("projects/-shared/other.jsonl")));
        Assert.False(engine.HasSession("abc"));
        await engine.DeleteSession("abc");
        await new ClaudeEngine("claude", temp.Combine("missing")).DeleteSession("abc");
    }

    [Fact]
    public async Task Claude_DeleteSession_RemovesEverythingTheToolKeptForItAndNothingOfOthers()
    {
        string workspace = Directory.CreateDirectory(temp.Combine("alive")).FullName;
        string alive = Regex.Replace(workspace, "[^a-zA-Z0-9]", "-");
        string gone = Regex.Replace(temp.Combine("gone"), "[^a-zA-Z0-9]", "-");
        string[] own = ["file-history/abc/1", "session-env/abc/x.sh", "tasks/abc/1.json", "debug/abc.txt", "todos/abc-agent-abc.json"];
        string[] others = ["file-history/xyz/1", "session-env/xyz/x.sh", "tasks/xyz/1.json", "debug/xyz.txt", "todos/xyz-agent-xyz.json", $"projects/{alive}/memory/MEMORY.md"];
        Assert.All([.. own, .. others], path => Write(path, "x"));
        Write($"projects/{alive}/abc.jsonl", "{\"type\":\"summary\"}", JsonSerializer.Serialize(new { cwd = workspace }));
        Write($"projects/{gone}/def.jsonl", JsonSerializer.Serialize(new { cwd = temp.Combine("gone") }));
        Write($"projects/{gone}/memory/MEMORY.md", "x");
        string log = Write($"logs/{alive}/mcp-logs-liveai/1.jsonl", "{\"sessionId\":\"abc\"}");
        string otherLog = Write($"logs/{alive}/mcp-logs-liveai/2.jsonl", "{\"sessionId\":\"xyz\"}");
        Write($"logs/{gone}/mcp-logs-liveai/1.jsonl", "{\"sessionId\":\"def\"}");
        ClaudeEngine engine = new("claude", temp.Path) { LogFolder = temp.Combine("logs") };

        await engine.DeleteSession("abc");
        await engine.DeleteSession("def");

        Assert.All(own, path => Assert.False(File.Exists(temp.Combine(path)), path));
        Assert.All(others, path => Assert.True(File.Exists(temp.Combine(path)), path));
        Assert.False(File.Exists(log));
        Assert.True(File.Exists(otherLog));
        Assert.False(Directory.Exists(temp.Combine($"projects/{gone}")));
        Assert.False(Directory.Exists(temp.Combine($"logs/{gone}")));
    }

    [Fact]
    public async Task Claude_DeleteSession_RemovesTheLogsOfAConversationThatWasNeverStored()
    {
        string log = Write("logs/-p/mcp-logs-liveai/1.jsonl", "{\"sessionId\":\"abc\"}");
        string other = Write("logs/-q/mcp-logs-liveai/1.jsonl", "{\"sessionId\":\"xyz\"}");

        await new ClaudeEngine("claude", temp.Path) { LogFolder = temp.Combine("logs") }.DeleteSession("abc");

        Assert.False(File.Exists(log));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task Claude_DeleteSession_RemovesAnEmptyMemoryWithTheLastConversation()
    {
        Write("projects/-p/abc.jsonl", "{}");
        Directory.CreateDirectory(temp.Combine("projects/-p/memory"));

        await new ClaudeEngine("claude", temp.Path).DeleteSession("abc");

        Assert.False(Directory.Exists(temp.Combine("projects/-p")));
    }

    [Fact]
    public async Task Claude_TheHistoryLeavesOutWhatNobodySaid()
    {
        string note = "<system-reminder>\\nNote from the host application: a note\\n</system-reminder>";
        Write("projects/-p/abc.jsonl",
            $$$"""{"type":"user","promptSource":"sdk","uuid":"u1","message":{"content":[{"type":"text","text":"{{{note}}}"},{"type":"text","text":"first"}]}}""",
            """{"type":"assistant","uuid":"a1","message":{"content":[{"type":"text","text":"one"}]}}""",
            """{"type":"user","message":{"content":"<command-name>/compact</command-name>"}}""",
            """{"type":"user","message":{"content":"<local-command-stdout>Compacted</local-command-stdout>"}}""",
            """{"type":"user","isCompactSummary":true,"isVisibleInTranscriptOnly":true,"message":{"content":"This session is being continued"}}""",
            $$$"""{"type":"user","promptSource":"sdk","uuid":"u2","message":{"content":"{{{note}}}\n\nsecond"}}""",
            """{"type":"user","message":{"content":[{"type":"text","text":"[Request interrupted by user]"}]}}""",
            """{"type":"user","rowSource":"harness","interruptedByCancel":true,"message":{"content":[{"type":"text","text":"[Request interrupted by user for tool use]"}]}}""",
            $$$"""{"type":"attachment","attachment":{"type":"queued_command","prompt":[{"type":"text","text":"{{{note}}}"},{"type":"text","text":"third"}]}}""",
            """{"type":"user","promptSource":"sdk","uuid":"u3","message":{"content":"<command-name> is a tag"}}""",
            """{"type":"assistant","uuid":"a2","message":{"content":[{"type":"text","text":"two"}]}}""");
        ClaudeEngine engine = new("claude", temp.Path);

        List<PromptHistoryEntry> newest = await engine.ReadHistory("abc").ToListAsync();

        Assert.Equal(["two", "<command-name> is a tag", "third", "second", "one", "first"], newest.Select(entry => entry.Text));
        Assert.Equal((1, 1), (newest[2].Point.Index, newest[^1].Point.Index));

        for (int index = 0; index < newest.Count; index++)
        {
            Assert.Equal(newest.Skip(index + 1), await engine.ReadHistory("abc", newest[index].Point).ToListAsync());
        }

        Assert.Equal("a1", (await engine.Branch(Record("abc").ToStart(null, null, null), newest[^1].Point)).ForkedAt);
    }

    [Fact]
    public async Task Claude_AMoveFollowsLinksAndShortensLongPathsAsTheToolDoes()
    {
        string real = Directory.CreateDirectory(temp.Combine("real")).FullName;
        Directory.CreateSymbolicLink(temp.Combine("link"), real);
        string deep = Directory.CreateDirectory(temp.Combine(string.Join('/', Enumerable.Repeat(new string('d', 40), 5)))).FullName;
        Write("projects/-old/abc.jsonl", "{}");
        ClaudeEngine engine = new("claude", temp.Path);

        await engine.MoveSession("abc", temp.Combine("link"));
        await engine.MoveSession("abc", deep);

        string[] folders = [.. Directory.GetDirectories(temp.Combine("projects")).Select(folder => Path.GetFileName(folder))];
        Assert.Contains(Regex.Replace(real, "[^a-zA-Z0-9]", "-"), folders);
        Assert.DoesNotContain(folders, folder => folder.EndsWith("-link", StringComparison.Ordinal));
        string shortened = Assert.Single(folders, folder => folder.Length > 200);
        Assert.Equal(Regex.Replace(deep, "[^a-zA-Z0-9]", "-")[..200], shortened[..200]);
        Assert.Matches("^-[0-9a-z]{1,6}$", shortened[200..]);
    }

    [Fact]
    public async Task Claude_MoveSession_CopiesTheConversationAndItsExtrasToTheFolderOfTheNewWorkingFolder()
    {
        Write("projects/-old/abc.jsonl", "{\"a\":1}");
        Write("projects/-old/abc/subagents/one.jsonl", "{}");
        string project = Directory.CreateDirectory(temp.Combine("my project.v2")).FullName;
        ClaudeEngine engine = new("claude", temp.Path);

        await engine.MoveSession("abc", project);

        string folder = temp.Combine($"projects/{Regex.Replace(project, "[^a-zA-Z0-9]", "-")}");
        Assert.Equal("{\"a\":1}", (await File.ReadAllTextAsync(Path.Combine(folder, "abc.jsonl"))).Trim());
        Assert.True(File.Exists(Path.Combine(folder, "abc/subagents/one.jsonl")));
        Assert.True(File.Exists(temp.Combine("projects/-old/abc.jsonl")));
    }

    [Fact]
    public async Task Claude_MoveSession_ToAFolderThatAlreadyHasTheConversation_LeavesItAlone()
    {
        string project = Directory.CreateDirectory(temp.Combine("project")).FullName;
        string folder = Regex.Replace(project, "[^a-zA-Z0-9]", "-");
        Write("projects/-old/abc.jsonl", "old");
        Write($"projects/{folder}/abc.jsonl", "newer");

        await new ClaudeEngine("claude", temp.Path).MoveSession("abc", project);

        Assert.Equal("newer", (await File.ReadAllTextAsync(temp.Combine($"projects/{folder}/abc.jsonl"))).Trim());
    }

    [Fact]
    public async Task Claude_MoveSession_OfAConversationThatIsGone_Fails()
        => await Assert.ThrowsAsync<PromptException>(() => new ClaudeEngine("claude", temp.Path).MoveSession("abc", temp.Path));

    [Fact]
    public async Task Claude_DeleteSession_AfterAMove_RemovesEveryCopy()
    {
        Write("projects/-old/abc.jsonl", "{}");
        string project = Directory.CreateDirectory(temp.Combine("project")).FullName;
        ClaudeEngine engine = new("claude", temp.Path);
        await engine.MoveSession("abc", project);

        await engine.DeleteSession("abc");

        Assert.False(engine.HasSession("abc"));
        Assert.Empty(Directory.EnumerateFiles(temp.Combine("projects"), "abc.jsonl", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Codex_DeleteSession_RemovesTheConversationAndTheDateFoldersItLeavesEmptyButNotTheRoot()
    {
        Write("sessions/2026/01/01/rollout-2026-01-01T00-00-00-abc.jsonl", "{}");
        Write("sessions/2026/01/02/rollout-2026-01-02T00-00-00-other.jsonl", "{}");
        Write("sessions/2027/05/05/rollout-2027-05-05T00-00-00-last.jsonl", "{}");
        CodexEngine engine = new("codex", temp.Path);

        await engine.DeleteSession("abc");
        await engine.DeleteSession("last");

        Assert.False(Directory.Exists(temp.Combine("sessions/2026/01/01")));
        Assert.True(File.Exists(temp.Combine("sessions/2026/01/02/rollout-2026-01-02T00-00-00-other.jsonl")));
        Assert.False(Directory.Exists(temp.Combine("sessions/2027")));
        Assert.True(Directory.Exists(temp.Combine("sessions")));
        await engine.DeleteSession("missing");
    }

    [Fact]
    public async Task Codex_DeleteSession_LetsTheToolForgetTheConversationAndRemovesWhatItLeaves()
    {
        string id = Guid.NewGuid().ToString();
        Write($"sessions/2026/01/01/rollout-2026-01-01T00-00-00-{id}.jsonl", "{}");
        string[] left = [$"shell_snapshots/{id}.123.sh", $"liveai/shell_snapshots/{id}.456.sh", $"liveai/thread-writer-locks/{id}.lock"];
        string other = Write("liveai/shell_snapshots/other.1.sh", "x");
        Assert.All(left, path => Write(path, "x"));
        FakeCodex fake = new(temp);

        await new CodexEngine(fake.Script(), temp.Path).DeleteSession(id);

        Assert.Equal([id], (await fake.Parameters("thread/delete")).Select(request => request.GetProperty("threadId").GetString()));
        Assert.All(left, path => Assert.False(File.Exists(temp.Combine(path)), path));
        Assert.True(File.Exists(other));
        Assert.Empty(Directory.EnumerateFiles(temp.Combine("sessions"), "*", SearchOption.AllDirectories));
    }
}
