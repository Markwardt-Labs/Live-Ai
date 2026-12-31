namespace Markwardt.LiveAi.Tests;

/// <summary>
/// An installed tool run against a <see cref="ScriptedModel" />, with a home of its own and no way out of this computer, so that no account is used. Set <c>LIVEAI_CLAUDE_COMMAND</c>, <c>LIVEAI_CODEX_COMMAND</c>, <c>LIVEAI_OPENCODE_COMMAND</c> or <c>LIVEAI_COPILOT_COMMAND</c> to run another installation than the one on the <c>PATH</c>.
/// </summary>
internal sealed class InstalledTool : ProviderHarness
{
    private readonly ScriptedModel model = new();

    private readonly PromptProvider provider;

    private readonly string wrapper;

    private readonly string state;

    public InstalledTool(PromptProvider provider)
    {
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
        Engine = MakeEngine(provider, wrapper, state, model.Url);
    }

    public static IPromptEngine MakeEngine(PromptProvider provider, string command, string state, string url)
        => provider switch
        {
            PromptProvider.Claude => new ClaudeEngine(command, state) { BaseUrl = new Uri(url) },
            PromptProvider.Codex => new CodexEngine(command, state) { BaseUrl = new Uri($"{url}/v1") },
            PromptProvider.Copilot => new CopilotEngine(command, state) { ModelServer = new Uri($"{url}/v1") },
            _ => new OpenCodeEngine(command, [$"{url}/v1"], null, PromptCapabilityModels.All("fake-model"), PromptCapabilityContexts.All(131072))
        };

    public override IPromptEngine Engine { get; }

    public ScriptedModel Model => model;

    public override PromptSetup Setup(string workspace)
        => provider switch
        {
            PromptProvider.Claude => new ClaudeSetup { WorkspacePath = workspace, ApiKey = "sk-ant-fake", BaseUrl = new Uri(model.Url) },
            PromptProvider.Codex => new CodexSetup { WorkspacePath = workspace, ApiKey = "sk-fake", BaseUrl = new Uri($"{model.Url}/v1") },
            PromptProvider.Copilot => new CopilotSetup { WorkspacePath = workspace },
            _ => new LocalSetup { WorkspacePath = workspace, Overrides = new PromptServerSettings { Server = new Uri($"{model.Url}/v1"), Models = PromptCapabilityModels.All("fake-model") } }
        };

    public override HostedSession Host(string workspace)
        => new() { Provider = provider, IsInstalled = true, Command = wrapper, State = state, Model = model.Url, Setup = Setup(workspace), Data = Temp.Combine("data"), Busy = Temp.Combine("busy") };

    public override void Stall()
        => model.Hold();

    public override string Given()
        => model.Conversation;

    public override IReadOnlyList<string> Seen()
        => model.Seen;

    public override async Task CheckLongResults(IPromptSession session)
    {
        session.Transient.Tools.Add(Bulk);

        Assert.Equal("re:mk-bulk-alpha", await session.Request("mk-bulk-alpha").WaitAsync(TimeSpan.FromSeconds(60)));

        string received = model.LongestResult;
        Assert.All(LongResult.Split('\n'), row => Assert.Contains(row, received, StringComparison.Ordinal));
    }

    public override async Task CheckOwnSearch(IPromptSession session, RecordingSearch search)
    {
        List<PromptEvent> events = await session.EventList("mk-find-beta").WaitAsync(TimeSpan.FromSeconds(60));

        PromptToolCallEvent call = Assert.Single(events.OfType<PromptToolCallEvent>());
        Assert.Equal(("liveai", "search_web", """{"query":"mk-find-beta"}"""), (call.Server, call.Name, call.Input));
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
