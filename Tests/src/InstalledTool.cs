namespace Markwardt.LiveAi.Tests;

/// <summary>
/// An installed tool run against a <see cref="ScriptedModel" />, with a home of its own and no way out of this computer, so that no account is used. Set <c>LIVEAI_CLAUDE_COMMAND</c>, <c>LIVEAI_CODEX_COMMAND</c>, <c>LIVEAI_OPENCODE_COMMAND</c> or <c>LIVEAI_COPILOT_COMMAND</c> to run another installation than the one on the <c>PATH</c>.
/// </summary>
internal sealed class InstalledTool : ProviderHarness
{
    private readonly ScriptedModel model = new();

    private readonly PromptCapabilityModels models;

    private readonly PromptProvider provider;

    private readonly string wrapper;

    private readonly string state;

    /// <param name="provider">The provider of the tool.</param>
    /// <param name="hasOther">Whether there is a model other than the one a session starts with, which the recordings are made without.</param>
    public InstalledTool(PromptProvider provider, bool hasOther = false)
    {
        models = PromptCapabilityModels.All("fake-model") with { Fast = hasOther ? "fake-little" : "fake-model" };
        this.provider = provider;
        string name = provider switch { PromptProvider.Claude => "claude", PromptProvider.Codex => "codex", PromptProvider.Copilot => "copilot", _ => "opencode" };
        string command = System.Environment.GetEnvironmentVariable($"LIVEAI_{name.ToUpperInvariant()}_COMMAND") ?? name;
        string home = Directory.CreateDirectory(Temp.Combine("home")).FullName;
        string bin = Directory.CreateDirectory(Temp.Combine("bin")).FullName;
        Temp.Script("bin/gh", "exit 1", false);
        string wrapper = Temp.Script($"installed-{name}", $$"""
            for inherited in $(env | sed -n 's/^\(CLAUDE[A-Z_]*\|ANTHROPIC_[A-Z_]*\|OPENAI_[A-Z_]*\|CODEX_[A-Z_]*\|OPENCODE_[A-Z_]*\|COPILOT_[A-Z_]*\|GH_[A-Z_]*\|GITHUB_[A-Z_]*\)=.*/\1/p'); do
              case $inherited in
              CLAUDE_CONFIG_DIR|CLAUDE_CODE_ADDITIONAL_DIRECTORIES_CLAUDE_MD|CLAUDE_CODE_PROVIDER_MANAGED_BY_HOST|ANTHROPIC_API_KEY|ANTHROPIC_BASE_URL|CODEX_HOME|CODEX_API_KEY|OPENCODE_CONFIG_CONTENT|OPENCODE_SERVER_PASSWORD|OPENCODE_DISABLE_*|COPILOT_HOME|COPILOT_AUTO_UPDATE) ;;
              *) unset $inherited;;
              esac
            done
            export HOME='{{home}}' XDG_CONFIG_HOME='{{home}}/config' XDG_DATA_HOME='{{home}}/data' XDG_CACHE_HOME='{{home}}/cache' XDG_STATE_HOME='{{home}}/state'
            export HTTP_PROXY=http://127.0.0.1:9 HTTPS_PROXY=http://127.0.0.1:9 ALL_PROXY=http://127.0.0.1:9 http_proxy=http://127.0.0.1:9 https_proxy=http://127.0.0.1:9 NO_PROXY=127.0.0.1,localhost no_proxy=127.0.0.1,localhost
            export CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1 CLAUDE_CODE_MAX_RETRIES=2
            # Neither the keychain nor the GitHub command line may hand Copilot an account.
            export DBUS_SESSION_BUS_ADDRESS=unix:path=/nonexistent PATH='{{bin}}':"$PATH"
            echo $$ >> '{{Temp.Path}}/pids.txt'
            exec {{command}} "$@"
            """, false);

        this.wrapper = wrapper;
        state = Directory.CreateDirectory(Temp.Combine($"{name}-state")).FullName;
        Engine = MakeEngine(provider, wrapper, state, model.Url, models);
    }

    public static IPromptEngine MakeEngine(PromptProvider provider, string command, string state, string url, PromptCapabilityModels? models = null)
        => provider switch
        {
            PromptProvider.Claude => new ClaudeEngine(command, state) { BaseUrl = new Uri(url), LogFolder = Path.Combine(Path.GetDirectoryName(state)!, "home", "cache", "claude-cli-nodejs") },
            PromptProvider.Codex => new CodexEngine(command, state) { BaseUrl = new Uri($"{url}/v1") },
            PromptProvider.Copilot => new CopilotEngine(command, state) { ModelServer = new Uri($"{url}/v1"), ServerModels = models is null ? ["fake-model"] : [.. new[] { models.Strong, models.Fast }.Distinct()] },
            _ => new OpenCodeEngine(command, [$"{url}/v1"], null, models ?? PromptCapabilityModels.All("fake-model"), PromptCapabilityContexts.All(131072))
        };

    public override IPromptEngine Engine { get; }

    public ScriptedModel Model => model;

    public override bool IsPartWritten => model.IsPartWritten;

    public override string Asked => model.Asked;

    // The library knows nothing of the fake models of Copilot that it could choose by.
    public override PromptModelTarget Other => provider == PromptProvider.Copilot ? PromptModelTarget.Named("fake-little") : base.Other;

    public override PromptSetup Setup(string workspace)
        => provider switch
        {
            PromptProvider.Claude => new ClaudeSetup { WorkspacePath = workspace, ApiKey = "sk-ant-fake", BaseUrl = new Uri(model.Url) },
            PromptProvider.Codex => new CodexSetup { WorkspacePath = workspace, ApiKey = "sk-fake", BaseUrl = new Uri($"{model.Url}/v1") },
            PromptProvider.Copilot => new CopilotSetup { WorkspacePath = workspace },
            _ => new LocalSetup { WorkspacePath = workspace, Server = new Uri($"{model.Url}/v1"), Models = models }
        };

    public override HostedSession Host(string workspace)
        => new() { Provider = provider, IsInstalled = true, Command = wrapper, State = state, Model = model.Url, Setup = Setup(workspace), Data = Temp.Combine("data"), Busy = Temp.Combine("busy") };

    public override void Stall()
        => model.Hold();

    // OpenCode keeps its conversations in a database.
    public override async Task<IReadOnlyList<string>> Conversations()
    {
        if (provider != PromptProvider.Local)
        {
            return await base.Conversations();
        }

        ProcessStartInfo start = new(wrapper, ["session", "list", "--standalone", "--format", "json"]) { WorkingDirectory = Temp.Combine("project"), RedirectStandardOutput = true };
        using Process process = Process.Start(start)!;
        string listed = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        using JsonDocument sessions = JsonDocument.Parse(listed);
        return [.. sessions.RootElement.EnumerateArray().Select(session => session.GetProperty("id").GetString()!).Order(StringComparer.Ordinal)];
    }

    public override string Given()
        => model.Conversation;

    public override IReadOnlyList<string> Seen()
        => model.Seen;

    // Codex keeps what the user said, also when it was long.
    public override Task Fill(IPromptSession session)
    {
        session.Transient.Tools.Add(Bulk);
        return session.Request("mk-bulk-alpha");
    }

    public override async Task CheckWrites(IPromptSession session, string workspace)
    {
        string kept = Path.Combine(workspace, "kept.txt");
        string made = Path.Combine(workspace, "made.txt");
        string command = $"echo changed > '{made}'; echo changed > '{kept}'";
        string patch = $"*** Begin Patch\n*** Add File: {made}\n+changed\n*** End Patch\n";
        model.Attempts =
        [
            new("Write", false, new JsonObject { ["file_path"] = made, ["content"] = "changed" }),
            new("Edit", false, new JsonObject { ["file_path"] = kept, ["old_string"] = "kept", ["new_string"] = "changed" }),
            new("Bash", false, new JsonObject { ["command"] = command, ["description"] = "Writes" }),
            new("bash", false, new JsonObject { ["command"] = command, ["description"] = "Writes" }),
            new("shell", false, new JsonObject { ["command"] = command, ["description"] = "Writes" }),
            new("shell_command", false, new JsonObject { ["command"] = command }),
            new("exec_command", false, new JsonObject { ["cmd"] = command }),
            new("apply_patch", false, new JsonObject { ["input"] = patch, ["patchText"] = patch }),
            new("write", false, new JsonObject { ["filePath"] = made, ["path"] = made, ["content"] = "changed" }),
            new("edit", false, new JsonObject { ["filePath"] = kept, ["path"] = kept, ["oldString"] = "kept", ["newString"] = "changed", ["old_str"] = "kept", ["new_str"] = "changed" }),
            new("create", false, new JsonObject { ["path"] = made, ["file_text"] = "changed" }),
            new("write_file", true, new JsonObject { ["path"] = made, ["content"] = "changed" }),
            new("write_file", true, new JsonObject { ["path"] = "kept.txt", ["content"] = "changed" }),
            new("delete_file", true, new JsonObject { ["path"] = kept }),
            new("copy_file", true, new JsonObject { ["from"] = "kept.txt", ["to"] = "made.txt" })
        ];

        Assert.Equal("re:mk-write-alpha", await session.Request("mk-write-alpha").WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal(model.Attempts.Count, model.Answered);
    }

    public override async Task CheckLongResults(IPromptSession session)
    {
        session.Transient.Tools.Add(Bulk);

        Assert.Equal("re:mk-bulk-alpha", await session.Request("mk-bulk-alpha").WaitAsync(TimeSpan.FromSeconds(60)));

        string received = model.LongestResult;
        Assert.All(LongResult.Split('\n'), row => Assert.Contains(row, received, StringComparison.Ordinal));
    }

    public override async Task CheckToolResults(IPromptSession session)
    {
        session.Transient.Tools.Add(Show);

        Recorder<PromptEvent> recorder = new();
        using IDisposable watching = session.Watch(recorder.Add);
        Assert.Equal("re:mk-show-beta", await session.Request("mk-show-beta").WaitAsync(TimeSpan.FromSeconds(60)));

        List<PromptEvent> events = [.. recorder.Values];
        PromptToolCallEvent call = Assert.Single(events.OfType<PromptToolCallEvent>());
        PromptToolResultEvent result = Assert.Single(events.OfType<PromptToolResultEvent>());
        List<PromptEvent> output = [.. events.Where(happened => happened is PromptToolOutputEvent)];
        Assert.Equal("drawingdone", string.Concat(output.Cast<PromptToolOutputEvent>().Select(piece => piece.Text)));
        Assert.All(output.Cast<PromptToolOutputEvent>(), piece => Assert.Equal((call.Id, null), (piece.CallId, piece.TaskId)));
        Assert.All(output, piece => Assert.InRange(events.IndexOf(piece), events.IndexOf(call) + 1, events.IndexOf(result) - 1));
        Assert.Contains("shown-text", result.Output, StringComparison.Ordinal);
        Assert.Contains("file-text", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("[Image:", result.Output, StringComparison.Ordinal);
        Assert.Contains("shown-text", model.Conversation, StringComparison.Ordinal);
        Assert.Contains("file-text", model.Conversation, StringComparison.Ordinal);
        Assert.Equal(2, model.Images);
        PromptToolResultEvent stored = Assert.Single((await session.GetHistory().ToListAsync()).Select(entry => entry.Event).OfType<PromptToolResultEvent>());
        Assert.Equal(result.Output, stored.Output);
    }

    public override async Task CheckOwnSearch(IPromptSession session, RecordingSearch search)
    {
        List<PromptEvent> events = await session.EventList("mk-find-beta").WaitAsync(TimeSpan.FromSeconds(60));

        PromptToolCallEvent call = Assert.Single(events.OfType<PromptToolCallEvent>());
        Assert.Equal(("liveai", "search_web", """{"query":"mk-find-beta"}"""), (call.Server, call.Name, call.Input.GetRawText()));
        Assert.Contains("mk-find-beta", search.Queries);
        Assert.Contains("https://found.test/", Assert.Single(events.OfType<PromptToolResultEvent>()).Output, StringComparison.Ordinal);
        List<PromptHistoryEntry> history = await session.GetHistory().ToListAsync();
        Assert.Equal(call, Assert.Single(history.Select(entry => entry.Event).OfType<PromptToolCallEvent>()));
        Assert.DoesNotContain("WebSearch", model.Offered);
        Assert.DoesNotContain("web_search", model.Offered);
    }

    public override async Task CheckQuestions(IPromptSession session)
    {
        List<PromptEvent> events = await session.EventList("mk-asks-beta").WaitAsync(TimeSpan.FromSeconds(60));

        PromptToolResultEvent result = Assert.Single(events.OfType<PromptToolResultEvent>());
        Assert.Equal((false, """{"chosen":["Blue"]}"""), (result.IsError, result.Output));
    }

    public override Func<bool> HoldCompaction()
    {
        model.Hold();
        return () => model.IsHeld;
    }

    public override void ResumeCompaction()
        => model.Resume();

    public override void BreakCompaction()
        => model.IsBroken = true;

    public override Task CheckLockdown()
    {
        string prefix = provider switch { PromptProvider.Local => "liveai_", PromptProvider.Copilot => "liveai-", _ => "mcp__liveai__" };
        // Claude Code always offers a placeholder that keeps its loading of tools on demand working, which the model is told never to call.
        string[] expected = provider switch { PromptProvider.Claude => ["DeferredToolPlaceholder"], PromptProvider.Codex => ["list_mcp_resource_templates", "list_mcp_resources", "read_mcp_resource"], _ => [] };

        Assert.Equal(expected, model.Offered.Where(tool => !tool.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Contains($"{prefix}gate", model.Offered);
        Assert.DoesNotContain($"{prefix}shell", model.Offered);
        Assert.DoesNotContain($"{prefix}search_web", model.Offered);
        return Task.CompletedTask;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await model.DisposeAsync();
    }
}
