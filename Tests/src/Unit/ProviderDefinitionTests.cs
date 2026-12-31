namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ProviderDefinitionTests
{
    private readonly PromptEnvironment environment = new() { ClaudeApiKey = "claude-key", CodexApiKey = "codex-key", CopilotApiKey = "copilot-key" };

    private readonly IProviderDefinition.IFactory factory = new IProviderDefinition.Factory();

    [Fact]
    public void ASetupWithoutAKeyGetsTheKeyOfTheEnvironmentAndKeepsItsOwnOtherwise()
    {
        Assert.Equal(new ClaudeSetup { ApiKey = "claude-key" }, factory.Create(new ClaudeSetup(), environment).Keyed);
        Assert.Equal(new CodexSetup { ApiKey = "codex-key" }, factory.Create(new CodexSetup(), environment).Keyed);
        Assert.Equal(new CodexSetup { ApiKey = "own" }, factory.Create(new CodexSetup { ApiKey = "own" }, environment).Keyed);
        Assert.Equal(new CopilotSetup { ApiKey = "copilot-key" }, factory.Create(new CopilotSetup(), environment).Keyed);
        Assert.Equal(new CopilotSetup { ApiKey = "own" }, factory.Create(new CopilotSetup { ApiKey = "own" }, environment).Keyed);
        Assert.Null(factory.Create(new ClaudeSetup(), environment).ApiKey);
        Assert.Null(factory.Create(new LocalSetup(), environment).ApiKey);
    }

    [Fact]
    public void EveryKindOfSetupHasItsOwnEngine()
    {
        LocalSetup local = new() { Overrides = new PromptServerSettings { Models = PromptCapabilityModels.All("model") } };

        Assert.Equal(
            [PromptProvider.Claude, PromptProvider.Codex, PromptProvider.Local, PromptProvider.Copilot],
            new PromptSetup[] { new ClaudeSetup(), new CodexSetup(), local, new CopilotSetup() }.Select(setup => factory.Create(setup, environment).CreateEngine().Provider));
    }

    [Fact]
    public void SetupsShareAnEngineOnlyWhenWhatItIsMadeFromIsTheSame()
    {
        string plain = factory.Create(new ClaudeSetup { ApiKey = "one" }, environment).EngineKey;

        Assert.Equal(plain, factory.Create(new ClaudeSetup { ApiKey = "two" }, environment).EngineKey);
        Assert.NotEqual(plain, factory.Create(new ClaudeSetup { Models = PromptCapabilityModels.All("model") }, environment).EngineKey);
        Assert.NotEqual(plain, factory.Create(new CodexSetup(), environment).EngineKey);
    }

    [Fact]
    public void ABlankModelAndALocalSetupWithoutModelsAreRefused()
    {
        Assert.Throws<ArgumentException>(() => factory.Create(new ClaudeSetup { Models = PromptCapabilityModels.All(" ") }, environment).Check());
        Assert.Throws<ArgumentException>(() => factory.Create(new LocalSetup(), environment).Check());
        factory.Create(new CodexSetup(), environment).Check();
    }
}
