namespace Markwardt.LiveAi.Tests.Unit;

public sealed class InheritedVariablesTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly IProviderDefinition.IFactory definitions = new IProviderDefinition.Factory();

    public void Dispose()
        => temp.Dispose();

    private PromptEngineStart Given(string? apiKey = null)
        => new() { WorkingFolder = temp.Path, Instructions = string.Empty, ApiKey = apiKey };

    private IPromptEngine Claude(Uri? address = null)
        => new ClaudeEngine("claude", temp.Combine("claude-state")) { BaseUrl = address };

    private IPromptEngine Codex(Uri? address = null)
        => new CodexEngine(temp.Script("codex", "exit 0"), Directory.CreateDirectory(temp.Combine("codex-state")).FullName) { BaseUrl = address };

    [Fact]
    public void Remove_TakesOutTheListedVariablesAndNoOthers()
    {
        ProcessStartInfo start = new("tool");
        start.Environment["ANTHROPIC_API_KEY"] = "key";
        start.Environment["CLAUDE_CODE_OAUTH_TOKEN"] = "token";

        new ClaudeVariables().Remove(start);

        Assert.False(start.Environment.ContainsKey("ANTHROPIC_API_KEY"));
        Assert.Equal("token", start.Environment["CLAUDE_CODE_OAUTH_TOKEN"]);
    }

    [Fact]
    public void Lists_KeepTheSignInsOfSubscriptions()
    {
        Assert.DoesNotContain("CLAUDE_CODE_OAUTH_TOKEN", new ClaudeVariables().Names);
        Assert.DoesNotContain("CODEX_ACCESS_TOKEN", new CodexVariables().Names);
        Assert.Contains("OPENCODE_PASSWORD", new OpenCodeVariables().Names);
        Assert.Contains("OPENROUTER_API_KEY", new OpenCodeVariables().Names);
    }

    [Fact]
    public void Claude_WithAKey_IgnoresTheKeysOfTheSettingsFile()
    {
        ProcessStartInfo start = Claude().CreatePersistentStart(Given("key"));

        Assert.Equal("key", start.Environment["ANTHROPIC_API_KEY"]);
        Assert.Equal("1", start.Environment["CLAUDE_CODE_PROVIDER_MANAGED_BY_HOST"]);
    }

    [Fact]
    public void Claude_WithoutAKey_KeepsTheSubscriptionSignIn()
        => Assert.False(Claude().CreatePersistentStart(Given()).Environment.ContainsKey("CLAUDE_CODE_PROVIDER_MANAGED_BY_HOST"));

    [Fact]
    public async Task Claude_WithAnAddress_UsesItEverywhere()
    {
        IPromptEngine engine = Claude(new Uri("http://proxy.test:8080/"));

        Assert.Equal("http://proxy.test:8080", engine.CreatePersistentStart(Given()).Environment["ANTHROPIC_BASE_URL"]);
        Assert.Equal("http://proxy.test:8080", (await engine.CreateTestStart(null)).Environment["ANTHROPIC_BASE_URL"]);
    }

    [Fact]
    public async Task Codex_WithAnAddress_SetsItAfterTheCommand()
    {
        IPromptEngine engine = Codex(new Uri("http://proxy.test/v1"));
        await engine.Prepare(Given());
        string[] arguments = [.. engine.CreatePersistentStart(Given()).ArgumentList];

        Assert.Contains("openai_base_url=\"http://proxy.test/v1\"", arguments);
        Assert.True(Array.IndexOf(arguments, "openai_base_url=\"http://proxy.test/v1\"") > Array.IndexOf(arguments, "app-server"));
    }

    [Fact]
    public void OpenCode_Server_HasTheLibrarysPasswordUnderBothNames()
    {
        ProcessStartInfo start = ((IPromptEngine)new OpenCodeEngine("opencode", [], null, PromptCapabilityModels.All("fake/model"))).CreatePersistentStart(Given());

        Assert.NotEmpty(start.Environment["OPENCODE_SERVER_PASSWORD"]!);
        Assert.Equal(start.Environment["OPENCODE_SERVER_PASSWORD"], start.Environment["OPENCODE_PASSWORD"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Filled_TakesTheAddressOfTheEnvironmentOnlyWhereTheSetupHasNone(bool claude)
    {
        PromptEnvironment environment = new() { ClaudeBaseUrl = new Uri("http://claude.test"), CodexBaseUrl = new Uri("http://codex.test") };
        Uri own = new("http://own.test");

        PromptSetup unnamed = claude ? new ClaudeSetup() : new CodexSetup();
        PromptSetup named = claude ? new ClaudeSetup { BaseUrl = own } : new CodexSetup { BaseUrl = own };

        Assert.Equal(new Uri(claude ? "http://claude.test" : "http://codex.test"), Address(Filled(definitions.Create(unnamed, environment), false)));
        Assert.Equal(own, Address(Filled(definitions.Create(named, environment), false)));
        Assert.NotEqual(definitions.Create(unnamed, environment).EngineKey, definitions.Create(named, environment).EngineKey);
    }

    [Fact]
    public void AHelper_WithAKeyOfItsOwn_IsNotGivenTheAddressOfTheEnvironment()
    {
        PromptEnvironment environment = new() { ClaudeBaseUrl = new Uri("http://claude.test"), ClaudeApiKey = "shared" };
        ClaudeSetup own = new() { ApiKey = "own" };
        ClaudeSetup none = new();

        Assert.Null(Address(Filled(definitions.Create(own, environment), true)));
        Assert.Equal(new Uri("http://claude.test"), Address(Filled(definitions.Create(none, environment), true)));
    }

    [Theory]
    [InlineData("proxy.test")]
    [InlineData("ftp://proxy.test")]
    public void Check_AnAddressThatIsNoWebAddress_Throws(string address)
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => definitions.Create(new CodexSetup { BaseUrl = new Uri(address, UriKind.RelativeOrAbsolute) }, new PromptEnvironment()).Check());

    [Fact]
    public async Task Create_StoresThatTheAddressCameFromTheEnvironmentAndNotTheAddress()
    {
        Prompter prompter = new(temp.Combine("data"), environment: new PromptEnvironment { ClaudeBaseUrl = new Uri("http://claude.test") });
        await using IPromptSession session = await prompter.Create(new ClaudeSetup());

        PromptSessionLink? link = await new PromptSessionStore(temp.Combine("data")).Find(Guid.Parse(session.Id));

        Assert.Null(Address(link!.Setup!));
        Assert.Equal(PromptEnvironmentParts.Address, link.FromEnvironment);
    }

    public static TheoryData<PromptSetup, string> Setups => new()
    {
        { new ClaudeSetup(), "ANTHROPIC_API_KEY" },
        { new CodexSetup(), "OPENAI_API_KEY" },
        { new CopilotSetup(), "GITHUB_TOKEN" },
        { new LocalSetup { Model = "m" }, "OPENROUTER_API_KEY" }
    };

    [Theory]
    [MemberData(nameof(Setups))]
    public async Task TheVariablesOfTheEnvironment_ReachEveryToolButNotAsItsKey(PromptSetup setup, string key)
    {
        string command = temp.Script("tool", "exit 0");
        string folder = Directory.CreateDirectory(temp.Combine("state")).FullName;
        PromptEnvironment environment = new() { ClaudeCommand = command, CodexCommand = command, CopilotCommand = command, LocalCommand = command, ClaudeConfigFolder = folder, CodexConfigFolder = folder, CopilotConfigFolder = folder, ToolVariables = new Dictionary<string, string?> { ["LIVEAI_TEST_GIVEN"] = "given", ["PATH"] = null, [key] = "secret" } };
        IProviderDefinition definition = definitions.Create(setup, environment);
        IPromptEngine engine = definition.CreateEngine();
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));

        if (setup is CodexSetup)
        {
            await engine.Prepare(Given(), limit.Token);
        }

        ProcessStartInfo start = engine.CreatePersistentStart(Given());

        Assert.Equal("given", start.Environment["LIVEAI_TEST_GIVEN"]);
        string path = start.Environment.TryGetValue("PATH", out string? left) ? left! : "none";
        Assert.NotEqual(System.Environment.GetEnvironmentVariable("PATH"), path);
        Assert.DoesNotContain(string.Empty, path.Split(Path.PathSeparator));
        Assert.False(start.Environment.TryGetValue(key, out string? found) && found == "secret");
        Assert.NotEqual(definition.EngineKey, definitions.Create(setup, environment with { ToolVariables = new Dictionary<string, string?>() }).EngineKey);
        Assert.Equal(definition.EngineKey, definitions.Create(setup, environment with { ToolVariables = new Dictionary<string, string?>(environment.ToolVariables.Reverse()) }).EngineKey);
    }

    [Theory]
    [InlineData("A=B", "x")]
    [InlineData(" ", "x")]
    [InlineData("CODEX_HOME", "x")]
    [InlineData("x", "A=B")]
    [InlineData("x", "LIVEAI_TEMP")]
    public async Task VariablesThatCannotBeSet_AreRefusedBeforeASessionIsMade(string tool, string command)
    {
        await using Prompter prompter = new(temp.Combine("data"), environment: new PromptEnvironment { ToolVariables = new Dictionary<string, string?> { [tool] = null }, CommandVariables = new Dictionary<string, string?> { [command] = "x" } });

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(new ClaudeSetup()));
        Assert.Equal(PromptFailureKind.Configuration, (await prompter.Test(new ClaudeSetup())).Failure?.Kind);
    }

    private PromptSetup Filled(IProviderDefinition definition, bool isHelper)
        => definition.Filled(isHelper ? definition.TakenByHelper : definition.Taken);

    private Uri? Address(PromptSetup setup)
        => setup switch { ClaudeSetup claude => claude.BaseUrl, CodexSetup codex => codex.BaseUrl, _ => null };
}
