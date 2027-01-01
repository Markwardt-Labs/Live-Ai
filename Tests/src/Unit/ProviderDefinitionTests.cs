namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ProviderDefinitionTests
{
    private readonly PromptEnvironment environment = new() { ClaudeApiKey = "claude-key", CodexApiKey = "codex-key", CopilotApiKey = "copilot-key" };

    private readonly IProviderDefinition.IFactory factory = new IProviderDefinition.Factory();

    private PromptSetup Filled(PromptSetup setup)
    {
        IProviderDefinition definition = factory.Create(setup, environment);
        return definition.Filled(definition.Taken);
    }

    [Fact]
    public void ASetupWithoutAKeyGetsTheKeyOfTheEnvironmentAndKeepsItsOwnOtherwise()
    {
        Assert.Equal(new ClaudeSetup { ApiKey = "claude-key" }, Filled(new ClaudeSetup()));
        Assert.Equal(new CodexSetup { ApiKey = "codex-key" }, Filled(new CodexSetup()));
        Assert.Equal(new CodexSetup { ApiKey = "own" }, Filled(new CodexSetup { ApiKey = "own" }));
        Assert.Equal(new CopilotSetup { ApiKey = "copilot-key" }, Filled(new CopilotSetup()));
        Assert.Equal(new CopilotSetup { ApiKey = "own" }, Filled(new CopilotSetup { ApiKey = "own" }));
        Assert.Null(factory.Create(new ClaudeSetup(), environment).ApiKey);
        Assert.Null(factory.Create(new LocalSetup(), environment).ApiKey);
    }

    [Fact]
    public void WhatASetupTakesFromTheEnvironment_IsWhatItDoesNotNameAndTheEnvironmentHas()
    {
        PromptEnvironment full = new() { ClaudeApiKey = "key", ClaudeBaseUrl = new Uri("http://claude.test") };

        Assert.Equal(PromptEnvironmentParts.ApiKey | PromptEnvironmentParts.Address, factory.Create(new ClaudeSetup(), full).Taken);
        Assert.Equal(PromptEnvironmentParts.Address, factory.Create(new ClaudeSetup { ApiKey = "own" }, full).Taken);
        Assert.Equal(PromptEnvironmentParts.ApiKey, factory.Create(new ClaudeSetup { BaseUrl = new Uri("http://own.test") }, full).Taken);
        Assert.Equal(PromptEnvironmentParts.None, factory.Create(new ClaudeSetup(), new PromptEnvironment()).Taken);
        Assert.Equal(PromptEnvironmentParts.None, factory.Create(new LocalSetup(), full).Taken);
    }

    [Fact]
    public void AStoredSetup_GetsWhatItTookAsTheEnvironmentHasItNowAndNothingElse()
    {
        IProviderDefinition claude = factory.Create(new ClaudeSetup(), new PromptEnvironment { ClaudeApiKey = "new", ClaudeBaseUrl = new Uri("http://new.test") });

        Assert.Equal(new ClaudeSetup(), claude.Filled(PromptEnvironmentParts.None));
        Assert.Equal(new ClaudeSetup { ApiKey = "new", BaseUrl = new Uri("http://new.test") }, claude.Filled(PromptEnvironmentParts.ApiKey));
        Assert.Equal(new ClaudeSetup { BaseUrl = new Uri("http://new.test") }, claude.Filled(PromptEnvironmentParts.Address));
    }

    [Theory]
    [InlineData(false, false, 1, true)]
    [InlineData(true, false, 1, false)]
    [InlineData(true, false, 3, false)]
    [InlineData(true, false, 2, true)]
    [InlineData(false, true, 2, false)]
    [InlineData(false, false, 0, false)]
    public void WhatTheEnvironmentNoLongerHas_IsMissing(bool hasKey, bool hasAddress, int taken, bool missing)
    {
        IProviderDefinition claude = factory.Create(new ClaudeSetup(), new PromptEnvironment { ClaudeApiKey = hasKey ? "key" : null, ClaudeBaseUrl = hasAddress ? new Uri("http://claude.test") : null });

        Assert.Equal(missing ? PromptFailureKind.Authentication : null, claude.Missing((PromptEnvironmentParts)taken)?.Kind);
    }

    [Fact]
    public void EveryKindOfSetupHasItsOwnEngine()
    {
        LocalSetup local = new() { Models = PromptCapabilityModels.All("model") };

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
        PromptAssert.Refuses(PromptFailureKind.Configuration, () => factory.Create(new ClaudeSetup { Models = PromptCapabilityModels.All(" ") }, environment).Check());
        PromptAssert.Refuses(PromptFailureKind.Configuration, () => factory.Create(new LocalSetup(), environment).Check());
        factory.Create(new CodexSetup(), environment).Check();
    }

    [Fact]
    public void AnAccount_RunsOnItsOwnSignInAndNotOnTheKeyOfTheEnvironment()
    {
        string folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "account"));

        foreach (PromptSetup setup in (PromptSetup[])[new ClaudeSetup { Account = folder }, new CodexSetup { Account = folder }, new CopilotSetup { Account = folder }])
        {
            IProviderDefinition definition = factory.Create(setup, environment);
            definition.Check();
            Assert.Equal(PromptEnvironmentParts.None, definition.Taken);
            Assert.False(definition.IsMachine());
            Assert.Contains(folder, definition.EngineKey, StringComparison.Ordinal);
        }

        Assert.Contains("CLAUDE_CODE_OAUTH_TOKEN", factory.Create(new ClaudeSetup { Account = folder }, environment).Variables.Names);
        Assert.Contains("CODEX_ACCESS_TOKEN", factory.Create(new CodexSetup { Account = folder }, environment).Variables.Names);
        Assert.DoesNotContain("CLAUDE_CODE_OAUTH_TOKEN", factory.Create(new ClaudeSetup(), environment).Variables.Names);
    }

    [Fact]
    public void AnAccountOrConnectorThatCannotBeUsed_IsRefused()
    {
        PromptEnvironment plain = new();

        PromptAssert.Refuses(PromptFailureKind.Configuration, factory.Create(new ClaudeSetup { Account = "account" }, plain).Check);
        PromptAssert.Refuses(PromptFailureKind.Configuration, factory.Create(new CopilotSetup { Account = string.Empty }, plain).Check);
        PromptAssert.Refuses(PromptFailureKind.Configuration, factory.Create(new CodexSetup { Connectors = [" "] }, plain).Check);
        PromptAssert.Refuses(PromptFailureKind.Configuration, factory.Create(new CodexSetup { Connectors = ["Mail"], ApiKey = "key" }, plain).Check);
        PromptAssert.Refuses(PromptFailureKind.Configuration, factory.Create(new ClaudeSetup { Connectors = ["Mail"] }, environment).Check);
        factory.Create(new ClaudeSetup { Connectors = ["Mail"] }, plain).Check();
    }
}
