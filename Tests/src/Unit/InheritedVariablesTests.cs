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
    public void Codex_WithAnAddress_SetsItAfterTheCommand()
    {
        string[] arguments = [.. Codex(new Uri("http://proxy.test/v1")).CreatePersistentStart(Given()).ArgumentList];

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
    public void Keyed_TakesTheAddressOfTheEnvironmentOnlyWhereTheSetupHasNone(bool claude)
    {
        PromptEnvironment environment = new() { ClaudeBaseUrl = new Uri("http://claude.test"), CodexBaseUrl = new Uri("http://codex.test") };
        Uri own = new("http://own.test");

        PromptSetup unnamed = claude ? new ClaudeSetup() : new CodexSetup();
        PromptSetup named = claude ? new ClaudeSetup { BaseUrl = own } : new CodexSetup { BaseUrl = own };

        Assert.Equal(new Uri(claude ? "http://claude.test" : "http://codex.test"), Address(definitions.Create(unnamed, environment).Keyed));
        Assert.Equal(own, Address(definitions.Create(named, environment).Keyed));
        Assert.NotEqual(definitions.Create(unnamed, environment).EngineKey, definitions.Create(named, environment).EngineKey);
    }

    [Fact]
    public void ForHelper_WithAKeyOfItsOwn_IsNotGivenTheAddressOfTheEnvironment()
    {
        PromptEnvironment environment = new() { ClaudeBaseUrl = new Uri("http://claude.test"), ClaudeApiKey = "shared" };
        ClaudeSetup own = new() { ApiKey = "own" };
        ClaudeSetup none = new();

        Assert.Null(Address(definitions.Create(own, environment).ForHelper(own)));
        Assert.Equal(new Uri("http://claude.test"), Address(definitions.Create(none, environment).ForHelper(none)));
    }

    [Theory]
    [InlineData("proxy.test")]
    [InlineData("ftp://proxy.test")]
    public void Check_AnAddressThatIsNoWebAddress_Throws(string address)
        => Assert.Throws<ArgumentException>(() => definitions.Create(new CodexSetup { BaseUrl = new Uri(address, UriKind.RelativeOrAbsolute) }, new PromptEnvironment()).Check());

    [Fact]
    public async Task Create_CopiesTheAddressOfTheEnvironmentIntoTheStoredSession()
    {
        Prompter prompter = new(temp.Combine("data")) { Environment = new() { ClaudeBaseUrl = new Uri("http://claude.test") } };
        await using IPromptSession session = await prompter.Create(new ClaudeSetup());

        PromptSessionLink? link = await new PromptSessionStore(temp.Combine("data")).Find(Guid.Parse(session.Id));

        Assert.Equal(new Uri("http://claude.test"), Address(link!.Setup!));
    }

    private Uri? Address(PromptSetup setup)
        => setup switch { ClaudeSetup claude => claude.BaseUrl, CodexSetup codex => codex.BaseUrl, _ => null };
}
