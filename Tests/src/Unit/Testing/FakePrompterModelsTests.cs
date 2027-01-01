namespace Markwardt.LiveAi.Tests.Unit.Testing;

public sealed class FakePrompterModelsTests
{
    [Fact]
    public async Task ListModels_GivesWhatIsSetForTheSetup()
    {
        PromptModelChoice choice = new() { Id = "opus", Name = "Opus", Latest = new PromptModelVersion { ModelId = "opus" } };
        FakePrompter prompter = new() { Models = setup => setup is ClaudeSetup ? [choice] : [] };

        Assert.Equal([choice], (await prompter.ListModels(new ClaudeSetup())).Models);
        Assert.Empty((await prompter.ListModels(new CodexSetup())).Models);
    }

    [Fact]
    public async Task Resolve_EchoesWhatIsAskedForAndTheEnvironmentOtherwise()
    {
        FakePrompter prompter = new();

        PromptModelResolution byDefault = await prompter.Resolve(new ClaudeSetup());
        PromptModelResolution named = await prompter.Resolve(new ClaudeSetup(), PromptModelTarget.Named("opus"), PromptEffortTarget.Named("max"));

        Assert.Equal(("Fake Balanced", "high"), (byDefault.ModelId, byDefault.EffortLevel));
        Assert.Equal(("opus", "max"), (named.ModelId, named.EffortLevel));
    }

    [Fact]
    public async Task ASessionRecordsTheModelAPromptWasAskedOn()
    {
        FakePromptSession session = new FakePromptSession().Reply("hello");
        session.Configuration.Model = PromptModelTarget.Named("sol", "6.2");
        session.Configuration.Effort = PromptEffortTarget.Named("xhigh");

        await session.Request("hi");

        FakePrompt prompt = Assert.Single(session.Prompts);
        Assert.Equal(("sol", "6.2", "xhigh"), (prompt.Model.Name, prompt.Model.Version, prompt.Effort.Level));
        Assert.Equal("sol 6.2", session.Model?.ModelName);
    }
}
