namespace Markwardt.LiveAi.Tests.Unit;

[Collection("Processes")]
public sealed class CopilotEngineTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly CopilotEngine engine;

    public CopilotEngineTests()
        => engine = new CopilotEngine("copilot", temp.Combine("state"));

    public void Dispose()
        => temp.Dispose();

    private PromptEngineStart Given => new() { WorkingFolder = temp.Path, Instructions = "Be brief." };

    [Fact]
    public void SessionParameters_SwitchesOffEverythingCopilotBringsOfItsOwn()
    {
        JsonObject parameters = engine.SessionParameters(Given);

        Assert.Equal("""["mcp:*"]""", parameters["availableTools"]!.ToJsonString());
        Assert.Equal("""["github-mcp-server","githubiq"]""", parameters["disabledMcpServers"]!.ToJsonString());
        Assert.All(
            ["requestUserInput", "requestElicitation", "requestExitPlanMode", "requestAutoModeSwitch", "hooks", "enableConfigDiscovery", "enableFileHooks", "enableHostGitOperations", "enableSessionStore", "enableSkills", "enableOnDemandInstructionDiscovery", "enableSessionTelemetry"],
            name => Assert.False(parameters[name]!.GetValue<bool>(), name));
        Assert.All(["requestPermission", "enableManagedSettings", "customAgentsLocalOnly", "skipEmbeddingRetrieval"], name => Assert.True(parameters[name]!.GetValue<bool>(), name));
        Assert.False(parameters["memory"]!["enabled"]!.GetValue<bool>());
        Assert.False(parameters["largeOutput"]!["enabled"]!.GetValue<bool>());
        Assert.Equal(("in-memory", "in-memory"), (parameters["embeddingCacheStorage"]!.GetValue<string>(), parameters["mcpOAuthTokenStorage"]!.GetValue<string>()));
        Assert.Null(parameters["inference"]);
    }

    [Fact]
    public void SessionParameters_ReplacesTheCodingPromptWithTheInstructions()
    {
        JsonObject sections = engine.SessionParameters(Given)["systemMessage"]!["sections"]!.AsObject();

        Assert.Equal("Be brief.", sections["last_instructions"]!["content"]!.GetValue<string>());
        Assert.All(sections.Where(section => section.Key != "last_instructions"), section => Assert.Equal("remove", section.Value!["action"]!.GetValue<string>()));
        Assert.DoesNotContain("environment_limitations", sections.Select(section => section.Key));
    }

    [Fact]
    public void CreatePersistentStart_StartsAServerWithAFolderOfItsOwn()
    {
        ProcessStartInfo start = engine.CreatePersistentStart(Given);

        Assert.Equal(["--headless", "--stdio", "--no-auto-update", "--log-level", "error", "--disable-builtin-mcps"], start.ArgumentList);
        Assert.Equal(Path.Combine(temp.Combine("state"), "liveai"), start.Environment["COPILOT_HOME"]);
        Assert.Equal("false", start.Environment["COPILOT_AUTO_UPDATE"]);
    }

    [Fact]
    public void CreatePersistentStart_PassesTheTokenInTheEnvironmentAlone()
    {
        ProcessStartInfo start = engine.CreatePersistentStart(Given with { ApiKey = "secret-token" });

        Assert.Equal("secret-token", start.Environment[engine.TokenVariable]);
        Assert.Contains("--no-auto-login", start.ArgumentList);
        Assert.Contains($"--secret-env-vars={engine.TokenVariable}", start.ArgumentList);
        Assert.DoesNotContain(start.ArgumentList, argument => argument.Contains("secret-token", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetModels_ListsWhatTheAccountMayUseWithTheNewestFirst()
    {
        await using CopilotStandIn tool = new();

        IReadOnlyList<PromptModel> models = await tool.Engine.GetModels();

        Assert.Equal(["claude-sonnet-5", "claude-haiku-5"], models.Select(model => model.Id));
        Assert.Equal(["low", "medium", "high"], models[0].EffortSetting()!.Choices);
        Assert.True(models[0].CallsTools);
        Assert.True(((CopilotEngine)tool.Engine).FollowsSchemas("claude-haiku-5"));
    }

    [Fact]
    public async Task GetModels_WhenCopilotCannotBeStarted_IsEmptyWithAutoToFallBackOn()
    {
        CopilotEngine missing = new(temp.Combine("not-installed"), temp.Combine("state"));

        Assert.Empty(await missing.GetModels());
        Assert.Equal(["auto"], ((IPromptEngine)missing).FallbackModels.Select(model => model.Id));
    }

    [Theory]
    [InlineData("kimi-k3-pro", true)]
    [InlineData("claude-sonnet-5", false)]
    [InlineData("gpt-6-luna", false)]
    public void IsPassedOver_LeavesModelsOfOtherVendorsOutOfTheChoiceByCapability(string model, bool passed)
        => Assert.Equal(passed, engine.IsPassedOver(new PromptModel { Id = model }));

    [Fact]
    public void Models_AreGroupedByKindWithTheNewestVersionLatest()
    {
        PromptModel[] models = [new() { Id = "claude-sonnet-5", Name = "Claude Sonnet 5" }, new() { Id = "claude-sonnet-5.6", Name = "Claude Sonnet 5.6" }, new() { Id = "gpt-6.1-terra", Name = "GPT-6.1 Terra" }, new() { Id = "auto", Name = "Auto" }];

        IReadOnlyList<PromptModelChoice> choices = models.ToChoices(PromptProvider.Copilot);

        Assert.Equal(("claude-sonnet", "Claude Sonnet", "claude-sonnet-5.6"), choices.Where(choice => choice.Id == "claude-sonnet").Select(choice => (choice.Id, choice.Name, choice.Latest.ModelId)).Single());
        Assert.Equal(["5.6", "5"], choices.Single(choice => choice.Id == "claude-sonnet").Versions.Select(version => version.Number));
        Assert.Contains(choices, choice => choice.Id == "gpt-terra" && choice.Latest.Number == "6.1");
        Assert.Contains(choices, choice => choice.Id == "auto");
    }

    [Theory]
    [InlineData("gemini-helium", null)]
    [InlineData("gpt-6-luna", PromptCapability.Fast)]
    public void CapabilityOf_ReadsTheKindFromTheName(string model, PromptCapability? capability)
        => Assert.Equal(capability, model.CapabilityOf());

    [Fact]
    public void Setup_IsStoredWithItsKind()
    {
        PromptSetup setup = new CopilotSetup { Models = PromptCapabilityModels.All("model") };

        PromptSetup read = JsonSerializer.Deserialize<PromptSetup>(JsonSerializer.Serialize(setup))!;

        Assert.Equal(setup, read);
        Assert.DoesNotContain("secret", new CopilotSetup { ApiKey = "secret" }.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_LeavesOutQuotasWithoutALimit()
    {
        using JsonDocument quotas = JsonDocument.Parse("""{"chat":{"isUnlimitedEntitlement":true,"remainingPercentage":100},"premium_interactions":{"isUnlimitedEntitlement":false,"remainingPercentage":75,"resetDate":"2027-02-01T00:00:00Z"}}""");

        PromptWindow window = Assert.Single(engine.Windows(quotas.RootElement));

        Assert.Equal(("Month", 0.25, null), (window.Name, window.Used, window.Scope));
        Assert.Equal(new DateTimeOffset(2027, 2, 1, 0, 0, 0, TimeSpan.Zero), window.ResetsAt);
    }

    [Fact]
    public async Task ReadHistory_GivesTheConversationNewestFirstWithoutSubagents()
    {
        string id = Store(
            """{"type":"user.message","id":"a","data":{"content":"ask"}}""",
            """{"type":"tool.execution_start","id":"b","data":{"toolCallId":"1","mcpServerName":"liveai","mcpToolName":"read_file","arguments":{"path":"x"}}}""",
            """{"type":"tool.execution_complete","id":"c","data":{"toolCallId":"1","success":false,"error":{"message":"gone"}}}""",
            """{"type":"assistant.message","id":"d","agentId":"helper","data":{"content":"hidden"}}""",
            "not json",
            """{"type":"assistant.message","id":"e","data":{"content":"answer"}}""");

        List<PromptEvent> events = [];

        await foreach (PromptHistoryEntry entry in engine.ReadHistory(id))
        {
            events.Add(entry.Event);
        }

        Assert.Equal(
            [new PromptMessageEvent { Text = "answer" }, new PromptToolResultEvent { Id = "1", Output = "gone", IsError = true }, new PromptToolCallEvent { Id = "1", Server = "liveai", Name = "read_file", Input = JsonElement.Parse("""{"path":"x"}""") }, new PromptInputEvent { Text = "ask" }],
            events);
    }

    [Theory]
    [InlineData("""{"type":"abort","data":{}}""", true)]
    [InlineData("""{"type":"assistant.message","data":{"content":"answer"}}""", false)]
    public async Task WasInterrupted_SaysHowTheLatestPromptEnded(string last, bool interrupted)
    {
        string id = Store("""{"type":"user.message","data":{"content":"ask"}}""", last, """{"type":"assistant.turn_end","data":{}}""");

        Assert.Equal(interrupted, await engine.WasInterrupted(id));
    }

    [Fact]
    public async Task DeleteSession_RemovesOnlyASessionOfItsOwnFolder()
    {
        string id = Store("""{"type":"user.message","data":{}}""");

        await engine.DeleteSession("../..");
        Assert.True(engine.HasSession(id));
        string sessions = Directory.GetDirectories(temp.Path, "session-state", SearchOption.AllDirectories).Single();
        string held = Path.Combine(Directory.CreateDirectory(Path.Combine(sessions, ".session-operation-locks")).FullName, $"{id}.lock");
        File.WriteAllText(held, string.Empty);

        await engine.DeleteSession(id);

        Assert.False(engine.HasSession(id));
        Assert.False(File.Exists(held));
    }

    [Theory]
    [InlineData("AGENTS.md")]
    [InlineData(".github/copilot-instructions.md")]
    [InlineData(".github/instructions/a.instructions.md")]
    public void LeadsOut_SeesInstructionsThatAreLinksOutOfTheFolder(string name)
    {
        using TempFolder workspace = new();
        using TempFolder outside = new();
        File.WriteAllText(outside.Combine("secret"), "secret");
        Assert.False(engine.LeadsOut(workspace.Path));
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.Combine(name))!);
        File.CreateSymbolicLink(workspace.Combine(name), outside.Combine("secret"));

        Assert.True(engine.LeadsOut(workspace.Path));
    }

    [Theory]
    [InlineData("""{"errorType":"authentication","message":"m"}""", PromptFailureKind.Authentication)]
    [InlineData("""{"errorType":"query","statusCode":403,"message":"m"}""", PromptFailureKind.Authentication)]
    [InlineData("""{"errorType":"quota","message":"m"}""", PromptFailureKind.UsageLimit)]
    [InlineData("""{"errorType":"rate_limit","errorCode":"user_weekly_rate_limited","message":"m"}""", PromptFailureKind.UsageLimit)]
    [InlineData("""{"errorType":"rate_limit","statusCode":429,"message":"m"}""", PromptFailureKind.RateLimit)]
    [InlineData("""{"errorType":"query","statusCode":503,"message":"m"}""", PromptFailureKind.Overloaded)]
    [InlineData("""{"errorType":"query","statusCode":400,"message":"m"}""", PromptFailureKind.InvalidRequest)]
    [InlineData("""{"errorType":"context_limit","message":"m"}""", PromptFailureKind.ContextFull)]
    [InlineData("""{"errorType":"query","providerErrorCode":"context_length_exceeded","message":"m"}""", PromptFailureKind.ContextFull)]
    [InlineData("""{"errorType":"query","message":"m"}""", PromptFailureKind.Unknown)]
    public async Task AFailedTurnSaysWhatKindOfFailureItWas(string error, PromptFailureKind kind)
    {
        IReadOnlyList<PromptEngineEvent> events = await Run($$"""{"type":"session.error","data":{{error}}}""", """{"type":"session.idle","data":{}}""");

        PromptEngineEvent failed = Assert.Single(events, output => output.Kind == PromptEngineEventKind.Failed);
        Assert.Equal((kind, "m"), (failed.Failure!.Kind, failed.Failure.Message));
    }

    [Fact]
    public async Task AModelThatCopilotChangesIsReported()
    {
        IReadOnlyList<PromptEngineEvent> events = await Run("""{"type":"session.model_change","data":{"previousModel":"a","newModel":"b","cause":"rate_limit_auto_switch"}}""", """{"type":"session.idle","data":{}}""");

        Assert.Equal(new PromptModelChangedEvent { From = "a", To = "b", Reason = "rate_limit_auto_switch" }, Assert.Single(events.Select(output => output.Event).OfType<PromptModelChangedEvent>()));
    }

    [Fact]
    public async Task AnAnswerToASchemaOnlyAskedForInThePromptLosesItsCodeFence()
    {
        await using CopilotStandIn tool = new();
        await using IPromptProcess process = Open(tool);

        IReadOnlyList<PromptEngineEvent> events = await Run(process, "mk-fenced-a", schema: """{"type":"object","properties":{"word":{"type":"string"}}}""");

        Assert.Equal("""{"word":"mk-fenced-a"}""", Assert.Single(events, output => output.Kind == PromptEngineEventKind.Reply).Text);
    }

    [Fact]
    public async Task ReadingTheContextLeavesTheModelOfTheLastPrompt()
    {
        await using CopilotStandIn tool = new();
        await using IPromptProcess process = Open(tool, "claude-sonnet-5");
        await Run(process, "mk-say-a");

        await process.GetContext();

        Assert.DoesNotContain("session.model.switchTo", tool.Given(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATurnThatGoesIdleWithInputThatIsNeverRecordedEndsAllTheSame()
    {
        await using CopilotStandIn tool = new();
        await using IPromptProcess process = Open(tool);
        Task<IReadOnlyList<PromptEngineEvent>> running = Run(process, "mk-hold-a");

        while (!tool.IsBusy)
        {
            Assert.False(running.IsCompleted);
            await Task.Delay(20);
        }

        Assert.True(await process.Steer(new PromptInput { Text = "mk-lost-b", Id = "b", Model = "claude-haiku-5", Settings = new Dictionary<string, string>() }));
        IReadOnlyList<PromptEngineEvent> events = await running;

        Assert.Equal(PromptEngineEventKind.Finished, events[^1].Kind);

        // The queue is cleared without the turn waiting for it.
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));

        while (!tool.Given().Contains("session.queue.clear", StringComparison.Ordinal))
        {
            await Task.Delay(20, limit.Token);
        }
    }

    [Fact]
    public async Task ACompactionWhoseProcessDiesSaysWhatTheProcessWrote()
    {
        await using CopilotStandIn tool = new();
        await using IPromptProcess process = Open(tool);
        await Run(process, "mk-say-a");
        await File.WriteAllTextAsync(tool.Temp.Combine("dies"), string.Empty);

        PromptEngineEvent last = await process.Compact().LastAsync();

        Assert.Equal((PromptEngineEventKind.Failed, "it broke"), (last.Kind, last.Text));
        Assert.False(process.IsRunning);
    }

    [Fact]
    public async Task WhatACompactionUsedIsReportedAlsoWhenTheAnswerFollowsAtOnce()
    {
        await using CopilotStandIn tool = new();
        await using IPromptProcess process = Open(tool);
        await Run(process, "mk-say-a");

        for (int round = 0; round < 300; round++)
        {
            List<PromptEngineEvent> events = await process.Compact().ToListAsync();

            Assert.Equal(new PromptUsage { InputTokens = 7, OutputTokens = 3 }, Assert.Single(events.Select(output => output.Event).OfType<PromptUsageEvent>()).Usage);
        }
    }

    [Fact]
    public async Task AProcessThatWasStoppedCountsAsEndedAtOnce()
    {
        await using CopilotStandIn tool = new();
        await using IPromptProcess process = Open(tool);
        await Run(process, "mk-say-a");
        Assert.True(process.IsRunning);

        process.Stop();

        Assert.False(process.IsRunning);
    }

    private IPromptProcess Open(CopilotStandIn tool, string? model = null)
    {
        PromptEngineStart given = new() { WorkingFolder = tool.Temp.Path, Instructions = string.Empty, Model = model };
        return new TurnRunner().Open(tool.Engine, tool.Engine.CreatePersistentStart(given), given);
    }

    private async Task<IReadOnlyList<PromptEngineEvent>> Run(IPromptProcess process, string text, string? schema = null)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        List<PromptEngineEvent> events = [];

        await foreach (PromptEngineEvent output in process.Run(new PromptInput { Text = text, Model = "claude-haiku-5", Schema = schema, Settings = new Dictionary<string, string>() }, limit.Token))
        {
            events.Add(output);
        }

        return events;
    }

    private string Store(params string[] lines)
    {
        string id = Guid.NewGuid().ToString();
        string folder = Directory.CreateDirectory(Path.Combine(temp.Combine("state"), "liveai", "session-state", id)).FullName;
        File.WriteAllLines(Path.Combine(folder, "events.jsonl"), lines);
        return id;
    }

    private async Task<IReadOnlyList<PromptEngineEvent>> Run(params string[] script)
    {
        await using CopilotStandIn tool = new();
        await File.WriteAllLinesAsync(tool.Temp.Combine("script.jsonl"), script);
        await using IPromptProcess process = Open(tool);
        return await Run(process, "go");
    }
}
