namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSetupJsonTests
{
    [Fact]
    public void Claude_KeepsItsKindAndTheKeyButNotTheWorkspace()
    {
        PromptSetup options = new ClaudeSetup { ApiKey = "secret", WorkspacePath = "/project" };

        string json = JsonSerializer.Serialize(options);
        PromptSetup? back = JsonSerializer.Deserialize<PromptSetup>(json);

        Assert.DoesNotContain("/project", json, StringComparison.Ordinal);
        Assert.Equal(new ClaudeSetup { ApiKey = "secret" }, back);
    }

    [Fact]
    public void Codex_KeepsItsKindAndTheKeyAndNothingOfTheEnvironment()
    {
        PromptSetup options = new CodexSetup { ApiKey = "secret" };

        string json = JsonSerializer.Serialize(options);

        Assert.Equal(options, JsonSerializer.Deserialize<PromptSetup>(json));
        Assert.DoesNotContain("ommand", json, StringComparison.Ordinal);
        Assert.DoesNotContain("onfig", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ClaudeAndCodex_KeepTheModelsOfTheCapabilities()
    {
        PromptCapabilityModels models = new() { Fast = "a", Balanced = "b", Strong = "c", Max = "d" };

        foreach (PromptSetup options in (PromptSetup[])[new ClaudeSetup { Models = models }, new CodexSetup { Models = models }])
        {
            Assert.Equal(options, JsonSerializer.Deserialize<PromptSetup>(JsonSerializer.Serialize(options)));
            Assert.Contains("Balanced = b", options.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Local_KeepsTheServerTheModelsAndTheContextOfEachCapability()
    {
        PromptSetup options = new LocalSetup { Server = new Uri("http://box:11434/v1"), Models = new PromptCapabilityModels { Fast = "small", Balanced = "gemma4:26b", Strong = "big", Max = "huge" }, Contexts = new PromptCapabilityContexts { Fast = 4096, Max = 65536 } };

        PromptSetup? back = JsonSerializer.Deserialize<PromptSetup>(JsonSerializer.Serialize(options));

        Assert.Equal(options, back);
    }

    [Fact]
    public void Local_WithOneModel_ComesBackTheSame()
    {
        PromptSetup options = new LocalSetup { Model = "gemma4:26b" };

        PromptSetup? back = JsonSerializer.Deserialize<PromptSetup>(JsonSerializer.Serialize(options));

        Assert.Equal(options, back);
    }

    [Fact]
    public void ThePolymorphicSetupOfALinkComeBackAsTheSameKind()
    {
        PromptSessionLink link = new() { LastLoaded = TestModels.Loaded, Id = Guid.NewGuid(), Provider = PromptProvider.Codex, WorkingFolder = "/w", Setup = new CodexSetup(), IsImageGenerationAllowed = true, Capability = PromptCapability.Strong, Effort = PromptEffort.High, IsWebAllowed = true, Instructions = "Be brief." };

        string json = JsonSerializer.Serialize(link);
        PromptSessionLink? back = JsonSerializer.Deserialize<PromptSessionLink>(json);

        Assert.Equal(link, back);
    }

    [Fact]
    public void AnAccountAndItsConnectors_AreKept()
    {
        foreach (PromptSetup options in (PromptSetup[])[new ClaudeSetup { Account = "/accounts/a" }, new CodexSetup { Account = "/accounts/a" }, new CopilotSetup { Account = "/accounts/a" }])
        {
            Assert.Equal(options, JsonSerializer.Deserialize<PromptSetup>(JsonSerializer.Serialize(options)));
            Assert.Contains("Account = /accounts/a", options.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(["Mail"], Assert.IsType<ClaudeSetup>(JsonSerializer.Deserialize<PromptSetup>(JsonSerializer.Serialize<PromptSetup>(new ClaudeSetup { Connectors = ["Mail"] }))).Connectors);
        Assert.Contains("Connectors = Mail", new CodexSetup { Connectors = ["Mail"] }.ToString(), StringComparison.Ordinal);
    }
}
