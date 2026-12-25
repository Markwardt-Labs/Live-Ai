namespace Markwardt.LiveAi.Tests.Unit.Testing;

public sealed class FakePrompterModelsTests
{
    [Fact]
    public async Task ListModels_GivesWhatIsSetForTheSetup()
    {
        PromptModelChoice choice = new() { Id = "opus", Name = "Opus", Latest = new PromptModelVersion { ModelId = "opus" } };
        FakePrompter prompter = new() { Models = setup => setup is ClaudeSetup ? [choice] : [] };

        Assert.Equal([choice], await prompter.ListModels(new ClaudeSetup()));
        Assert.Empty(await prompter.ListModels(new CodexSetup()));
    }

    [Fact]
    public async Task ASessionRecordsTheModelAPromptWasAskedOn()
    {
        FakePromptSession session = new FakePromptSession().Reply("hello");
        session.Configuration.Model = "sol";
        session.Configuration.ModelVersion = "6.2";
        session.Configuration.EffortLevel = "xhigh";

        await session.Request("hi");

        FakePrompt prompt = Assert.Single(session.Prompts);
        Assert.Equal(("sol", "6.2", "xhigh"), (prompt.Model, prompt.ModelVersion, prompt.EffortLevel));
        Assert.Equal("sol 6.2", session.Descriptors["Model"]);
    }
}
