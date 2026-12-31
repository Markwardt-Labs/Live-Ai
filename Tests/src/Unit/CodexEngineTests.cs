namespace Markwardt.LiveAi.Tests.Unit;

public sealed class CodexEngineTests
{
    private readonly CodexEngine engine = new("codex", Path.Combine(Path.GetTempPath(), "liveai-codex-tests"));

    private PromptSessionRecord Record(Action<PromptSessionRecordBuilder>? change = null)
    {
        PromptSessionRecordBuilder builder = new();
        change?.Invoke(builder);
        return builder.Build(engine);
    }

    [Fact]
    public void CreatePersistentStart_PassesTheApiKeyInTheEnvironment()
    {
        ProcessStartInfo start = engine.CreatePersistentStart(Record().ToStart("key", null, null));

        Assert.Equal("key", start.Environment["CODEX_API_KEY"]);
        Assert.DoesNotContain("key", start.ArgumentList);
    }

    [Fact]
    public void CreatePersistentStart_LeavesCodexNoToolsAndNoneOfTheUsersSettings()
    {
        string root = Path.Combine(Path.GetTempPath(), "liveai-codex-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "auth.json"), "{}");
            File.WriteAllText(Path.Combine(root, "config.toml"), "[mcp_servers.own]");
            File.WriteAllText(Path.Combine(root, "models_cache.json"), """{"models":[{"slug":"gpt","apply_patch_tool_type":"freeform","tool_mode":"code_mode_only","multi_agent_version":"v2","shell_type":"shell_command"}]}""");
            CodexEngine chosen = new("codex", root);

            ProcessStartInfo start = chosen.CreatePersistentStart(Record(builder => builder.IsShellAllowed = true).ToStart(null, null, null));

            string home = Path.Combine(root, "liveai");
            string catalog = Path.Combine(home, "catalog.json");
            Assert.Equal(("codex", "/work", home), (start.FileName, start.WorkingDirectory, start.Environment["CODEX_HOME"]));
            Assert.False(File.Exists(Path.Combine(home, "config.toml")));
            Assert.Equal(Path.Combine(root, "auth.json"), new FileInfo(Path.Combine(home, "auth.json")).LinkTarget);
            Assert.Equal(Path.Combine(root, "sessions"), new FileInfo(Path.Combine(home, "sessions")).LinkTarget);
            Assert.All(["features.shell_tool=false", "features.view_image=false", "tools.update_plan.enabled=false", "agents.enabled=false", "web_search=\"disabled\"", "sandbox_mode=\"read-only\"", $"model_catalog_json=\"{catalog}\""], argument => Assert.Contains(argument, start.ArgumentList));
            Assert.DoesNotContain("tools.view_image=false", start.ArgumentList);
            Assert.Equal("""{"models":[{"slug":"gpt","shell_type":"disabled","supports_search_tool":false,"experimental_supported_tools":[]}]}""", File.ReadAllText(catalog));
            Assert.DoesNotContain(start.ArgumentList, argument => argument.Contains("trust_level"));
            Assert.Equal("#!/bin/sh\nexit 128\n", File.ReadAllText(Path.Combine(start.Environment["PATH"]!.Split(Path.PathSeparator)[0], "git")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void CreatePersistentStart_ForAConfinedWorkspaceDistrustsItAndBlocksGit()
    {
        string root = Path.Combine(Path.GetTempPath(), "liveai-codex-" + Guid.NewGuid().ToString("N"));

        try
        {
            ProcessStartInfo start = new CodexEngine("not-installed", root).CreatePersistentStart(Record().ToStart(null, null, null) with { IsUntrusted = true });

            Assert.Contains("projects={\"/work\"={trust_level=\"untrusted\"}}", start.ArgumentList);
            string git = Path.Combine(start.Environment["PATH"]!.Split(Path.PathSeparator)[0], "git");
            Assert.Equal("#!/bin/sh\nexit 128\n", File.ReadAllText(git));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("AGENTS.md")]
    [InlineData("AGENTS.override.md")]
    public void CreatePersistentStart_ForASandboxReadsNoInstructionsThroughALinkOutOfTheFolder(string name)
    {
        using TempFolder root = new();
        using TempFolder workspace = new();
        using TempFolder outside = new();
        File.WriteAllText(outside.Combine("secret"), "secret");
        CodexEngine chosen = new("not-installed", root.Path);
        PromptEngineStart given = Record().ToStart(null, null, null) with { WorkingFolder = workspace.Path };

        File.WriteAllText(workspace.Combine("AGENTS.md"), "rules");
        IList<string> kept = chosen.CreatePersistentStart(given).ArgumentList;
        File.Delete(workspace.Combine("AGENTS.md"));
        File.CreateSymbolicLink(workspace.Combine(name), outside.Combine("secret"));
        IList<string> refused = chosen.CreatePersistentStart(given).ArgumentList;

        Assert.True(given.IsSandboxed);
        Assert.Contains($"projects={{\"{workspace.Path}\"={{trust_level=\"untrusted\"}}}}", kept);
        Assert.DoesNotContain("project_doc_max_bytes=0", kept);
        Assert.Contains("project_doc_max_bytes=0", refused);
    }

    [Fact]
    public void CreatePersistentStart_WithTools_ConfiguresTheServerAndPassesTheSecretInTheEnvironment()
    {
        ProcessStartInfo start = engine.CreatePersistentStart(Record().ToStart(null, null, Tools()));

        Assert.Contains("mcp_servers.liveai.url=\"http://127.0.0.1:5555/mcp\"", start.ArgumentList);
        Assert.Contains("mcp_servers.liveai.bearer_token_env_var=\"LIVEAI_TOOLS_TOKEN\"", start.ArgumentList);
        Assert.Equal("secret-token", start.Environment["LIVEAI_TOOLS_TOKEN"]);
        Assert.DoesNotContain(start.ArgumentList, argument => argument.Contains("secret-token"));
    }

    [Fact]
    public void CreatePersistentStart_WithExternalServers_ConfiguresEachOfThemAndApprovesTheirTools()
    {
        PromptSessionRecord record = Record(builder => builder.McpServers = new Dictionary<string, PromptMcpServer>
        {
            ["files"] = PromptMcpServer.Stdio("npx", "-y", "se\"rver") with { EnvironmentVariables = new Dictionary<string, string> { ["KEY"] = "va\\lue" } },
            ["web"] = PromptMcpServer.Http("https://example.com/mcp", "WEB_TOKEN")
        });

        IList<string> arguments = engine.CreatePersistentStart(record.ToStart(null, null, null)).ArgumentList;

        Assert.Contains("mcp_servers.files.command=\"npx\"", arguments);
        Assert.Contains("mcp_servers.files.args=[\"-y\", \"se\\\"rver\"]", arguments);
        Assert.Contains("mcp_servers.files.env={\"KEY\" = \"va\\\\lue\"}", arguments);
        Assert.Contains("mcp_servers.files.default_tools_approval_mode=\"approve\"", arguments);
        Assert.Contains("mcp_servers.web.url=\"https://example.com/mcp\"", arguments);
        Assert.Contains("mcp_servers.web.bearer_token_env_var=\"WEB_TOKEN\"", arguments);
        Assert.Contains("mcp_servers.web.default_tools_approval_mode=\"approve\"", arguments);
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("mcp_servers.liveai"));
    }

    [Fact]
    public void CreatePersistentStart_WithAServerWithoutArgumentsOrEnvironment_SendsEmptyArguments()
    {
        IList<string> arguments = engine.CreatePersistentStart(Record(builder => builder.McpServers = new Dictionary<string, PromptMcpServer> { ["solo"] = PromptMcpServer.Stdio("tool") }).ToStart(null, null, null)).ArgumentList;

        Assert.Contains("mcp_servers.solo.args=[]", arguments);
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("mcp_servers.solo.env"));
    }

    [Fact]
    public void CreatePersistentStart_WithoutTools_ConfiguresNoServer()
        => Assert.DoesNotContain(engine.CreatePersistentStart(Record().ToStart(null, null, null)).ArgumentList, argument => argument.StartsWith("mcp_servers"));

    [Theory]
    [InlineData(false, "web_search=\"disabled\"")]
    [InlineData(true, "web_search=\"live\"")]
    public void CreatePersistentStart_SearchesTheWebOnlyWhenAllowed(bool search, string expected)
        => Assert.Contains(expected, engine.CreatePersistentStart(Record().ToStart(null, null, null) with { Search = search }).ArgumentList);

    [Fact]
    public void CreatePersistentStart_WithTools_ApprovesThemWithoutAskingBecauseTheLibraryAlreadyDecidedWhichAreOffered()
    {
        Assert.Contains("mcp_servers.liveai.default_tools_approval_mode=\"approve\"", engine.CreatePersistentStart(Record().ToStart(null, null, Tools())).ArgumentList);
        Assert.Contains("mcp_servers.liveai.tool_timeout_sec=3700", engine.CreatePersistentStart(Record().ToStart(null, null, Tools())).ArgumentList);
        Assert.DoesNotContain(engine.CreatePersistentStart(Record().ToStart(null, null, null)).ArgumentList, argument => argument.Contains("approval_mode"));
    }

    [Fact]
    public void FormatSchema_MakesEveryObjectStrictAtEveryLevel()
    {
        JsonElement schema = JsonDocument.Parse("""
            {
              "type": "object",
              "properties": {
                "name": { "type": "string" },
                "tags": { "type": "array", "items": { "type": "object", "properties": { "label": { "type": "string" }, "weight": { "type": "integer" } }, "required": ["label"] } },
                "extra": { "type": ["object", "null"], "properties": { "x": { "type": "integer" } } },
                "either": { "anyOf": [ { "type": "object", "properties": { "y": { "type": "string" } } }, { "type": "null" } ] }
              },
              "required": ["name"],
              "$defs": { "Shared": { "type": "object", "properties": { "z": { "type": "string" } } } }
            }
            """).RootElement;

        JsonElement formatted = JsonDocument.Parse(engine.FormatSchema(schema)!).RootElement;

        Assert.False(formatted.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["name", "tags", "extra", "either"], formatted.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        JsonElement properties = formatted.GetProperty("properties");
        JsonElement tag = properties.GetProperty("tags").GetProperty("items");
        Assert.False(tag.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["label", "weight"], tag.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.False(properties.GetProperty("extra").GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["x"], properties.GetProperty("extra").GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.False(properties.GetProperty("either").GetProperty("anyOf")[0].GetProperty("additionalProperties").GetBoolean());
        Assert.False(formatted.GetProperty("$defs").GetProperty("Shared").GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public void FormatSchema_TreatsAPropertyNamedLikeAKeywordAsAProperty()
    {
        JsonElement schema = JsonDocument.Parse("""{ "type": "object", "properties": { "properties": { "type": "object", "properties": { "a": { "type": "string" } } }, "type": { "type": "string" } } }""").RootElement;

        JsonElement formatted = JsonDocument.Parse(engine.FormatSchema(schema)!).RootElement;

        Assert.Equal(["properties", "type"], formatted.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.False(formatted.GetProperty("properties").GetProperty("properties").GetProperty("additionalProperties").GetBoolean());
        Assert.False(formatted.GetProperty("properties").TryGetProperty("additionalProperties", out JsonElement _));
    }

    [Fact]
    public void FormatSchema_LetsAPropertyThatMayBeLeftOutBeNull()
    {
        JsonElement schema = JsonDocument.Parse("""
            {
              "type": "object",
              "properties": {
                "kept": { "type": "string" },
                "text": { "type": "string" },
                "pick": { "type": "string", "enum": ["a"] },
                "either": { "anyOf": [ { "type": "string" } ] },
                "next": { "$ref": "#" }
              },
              "required": ["kept"]
            }
            """).RootElement;

        JsonElement properties = JsonDocument.Parse(engine.FormatSchema(schema)!).RootElement.GetProperty("properties");

        Assert.Equal("""{"type":"string"}""", properties.GetProperty("kept").GetRawText());
        Assert.Equal("""{"type":["string","null"]}""", properties.GetProperty("text").GetRawText());
        Assert.Equal("""{"type":["string","null"],"enum":["a",null]}""", properties.GetProperty("pick").GetRawText());
        Assert.Equal("""{"anyOf":[{"type":"string"},{"type":"null"}]}""", properties.GetProperty("either").GetRawText());
        Assert.Equal("""{"anyOf":[{"$ref":"#"},{"type":"null"}]}""", properties.GetProperty("next").GetRawText());
    }

    [Theory]
    [InlineData("""{ "type": "object" }""")]
    [InlineData("""{ "type": "object", "properties": { "map": { "type": "object", "additionalProperties": { "type": "string" } } } }""")]
    [InlineData("""{ "type": "object", "properties": { "free": {} } }""")]
    [InlineData("""{ "type": "object", "properties": { "one": { "oneOf": [ { "type": "string" } ] } } }""")]
    [InlineData("""{ "type": "object", "properties": { "list": { "type": "array" } } }""")]
    public void FormatSchema_GivesNoneForASchemaCodexRefuses(string schema)
        => Assert.Null(engine.FormatSchema(JsonDocument.Parse(schema).RootElement));

    [Fact]
    public void TheEngineHasASearchOfItsOwn()
        => Assert.True(((IPromptEngine)engine).NativeSearch);

    [Theory]
    [InlineData("""{"type":"webSearch","id":"w","query":"","action":{"type":"openPage","url":"https://a.test/"}}""", "https://a.test/")]
    [InlineData("""{"type":"webSearch","id":"w","action":{"type":"search","query":"q"}}""", "q")]
    [InlineData("""{"type":"webSearch","id":"w","query":""}""", "")]
    public void Read_TakesWhatASearchWasForFromWhereverTheEngineSaysIt(string item, string query)
    {
        using JsonDocument values = JsonDocument.Parse($$"""{"item":{{item}},"turnId":"t"}""");

        PromptToolResultEvent result = Assert.IsType<PromptToolResultEvent>(engine.Read("item/completed", values.RootElement, "t")[1].Event);

        Assert.Equal(query, result.Output);
    }

    [Fact]
    public void Read_TakesASearchOfTheEngineForAToolCallAndItsResult()
    {
        JsonElement item = JsonDocument.Parse("""{"item":{"type":"webSearch","id":"w","query":"q"},"turnId":"t"}""").RootElement;

        Assert.Empty(engine.Read("item/started", item, "t"));
        IReadOnlyList<PromptEngineEvent> events = engine.Read("item/completed", item, "t");

        Assert.Equal(2, events.Count);
        PromptEngineEvent started = events[0];
        PromptEngineEvent finished = events[1];
        Assert.Equal(new PromptToolCallEvent { Id = "w", Server = "liveai", Name = "search_web", Input = """{"query":"q"}""" }, started.Event);
        Assert.Equal(new PromptToolResultEvent { Id = "w", Output = "q", IsError = false }, finished.Event);
    }

    [Fact]
    public void Read_TurnsTheReasoningSummaryAndTheRawReasoningIntoThinkingEventsWithABlankLineBetweenSummaryParts()
    {
        JsonElement Values(string text) => JsonDocument.Parse(text).RootElement;

        PromptEngineEvent summary = Assert.Single(engine.Read("item/reasoning/summaryTextDelta", Values("""{"turnId":"t","itemId":"r","delta":"**Calculating**","summaryIndex":0}"""), "t"));
        PromptEngineEvent raw = Assert.Single(engine.Read("item/reasoning/textDelta", Values("""{"turnId":"t","itemId":"r","delta":"hmm","contentIndex":0}"""), "t"));
        PromptEngineEvent separator = Assert.Single(engine.Read("item/reasoning/summaryPartAdded", Values("""{"turnId":"t","itemId":"r","summaryIndex":1}"""), "t"));

        Assert.Equal(new PromptThinkingEvent { Text = "**Calculating**" }, summary.Event);
        Assert.Equal(new PromptThinkingEvent { Text = "hmm" }, raw.Event);
        Assert.Equal(new PromptThinkingEvent { Text = "\n\n" }, separator.Event);
        Assert.Empty(engine.Read("item/reasoning/summaryPartAdded", Values("""{"turnId":"t","itemId":"r","summaryIndex":0}"""), "t"));
        Assert.Empty(engine.Read("item/reasoning/summaryTextDelta", Values("""{"turnId":"t","itemId":"r","delta":""}"""), "t"));
        Assert.Empty(engine.Read("item/reasoning/summaryTextDelta", Values("""{"turnId":"other","itemId":"r","delta":"x"}"""), "t"));
    }

    [Fact]
    public void Read_ReportsTheToolSummarizingTheConversationAsANotice()
    {
        JsonElement item = JsonDocument.Parse("""{"item":{"type":"contextCompaction","id":"c"},"turnId":"t"}""").RootElement;

        PromptEngineEvent started = Assert.Single(engine.Read("item/started", item, "t"));

        Assert.Contains("summarized", Assert.IsType<PromptNoticeEvent>(started.Event).Text);
        Assert.Empty(engine.Read("item/completed", item, "t"));
    }

    [Fact]
    public void Flags_TellTheSessionThatTheToolIsDrivenThroughItsAppServer()
        => Assert.Equal((true, true, true), (engine.CanPersist, engine.KeepsInstructions, engine.SchemaPerTurn));

    [Fact]
    public void ThePromptsAreNotTakenAsLinesOrOneProcessPerPrompt()
    {
        Assert.Throws<NotSupportedException>(() => engine.CreateStart(Record().ToStart(null, null, null)));
        Assert.Throws<NotSupportedException>(() => engine.CreateAttachmentStart(Record().ToStart(null, null, null, [])));
        Assert.Throws<NotSupportedException>(() => engine.Frame(new PromptInput { Text = "hi", Model = "m" }));
        Assert.Throws<NotSupportedException>(() => engine.Plain(new PromptInput { Text = "hi", Model = "m" }));
    }

    [Fact]
    public void Attach_GivesAProcessThatTellsTheAiHowItCanWork()
    {
        using Process process = Process.Start(new ProcessStartInfo("true") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;

        Assert.IsType<CodexProcess>(engine.Attach(process, Record().ToStart(null, null, Tools())));
    }

    [Fact]
    public void Accepts_ImagesOnlyAndNeedsFiles()
    {
        Assert.All(new[] { "image/png", "image/jpeg", "image/gif", "image/webp" }, type => Assert.True(engine.Accepts(type)));
        Assert.All(new[] { "application/pdf", "text/plain", "application/zip" }, type => Assert.False(engine.Accepts(type)));
        Assert.True(engine.NeedsFiles);
    }

    private ToolEndpoint Tools()
        => new() { Url = "http://127.0.0.1:5555/mcp", Token = "secret-token", Names = ["alpha", "beta"] };
}
