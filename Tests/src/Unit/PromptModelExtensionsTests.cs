namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptModelExtensionsTests
{
    [Fact]
    public void Running_HasTheEffortApartFromTheOtherSettings()
    {
        PromptModel model = new()
        {
            Id = "claude-opus-4-7",
            Name = "Opus 4.7",
            Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "high"]), PromptModelSetting.Choose("fast", "Fast mode", ["false", "true"])]
        };

        PromptRunning running = model.Running(PromptProvider.Claude, new Dictionary<string, string> { ["effort"] = "high", ["fast"] = "true" });

        Assert.Equal((PromptProvider.Claude, "claude-opus-4-7", "Opus 4.7", "high"), (running.Provider, running.ModelId, running.ModelName, running.Effort));
        Assert.Equal([KeyValuePair.Create("fast", "true")], running.Settings);
    }

    [Fact]
    public void Running_OfAModelWithoutANameOrAnEffort_IsNamedByItsIdentifier()
    {
        PromptRunning running = new PromptModel { Id = "ollama/gemma4:26b" }.Running(PromptProvider.Local, new Dictionary<string, string>());

        Assert.Equal(("ollama/gemma4:26b", null), (running.ModelName, running.Effort));
        Assert.Empty(running.Settings);
    }

    [Fact]
    public void Running_IsEqualWhenTheSettingsAre()
    {
        PromptModel model = new() { Id = "m" };
        PromptRunning one = model.Running(PromptProvider.Codex, new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" });
        PromptRunning same = model.Running(PromptProvider.Codex, new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" });
        PromptRunning other = model.Running(PromptProvider.Codex, new Dictionary<string, string> { ["a"] = "1", ["b"] = "3" });

        Assert.Equal(one, same);
        Assert.Equal(one.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(one, other);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("a", "A")]
    [InlineData("high", "High")]
    [InlineData("Max", "Max")]
    public void Capitalized_UpperCasesTheFirstLetterOnly(string text, string expected)
        => Assert.Equal(expected, text.Capitalized());
}
