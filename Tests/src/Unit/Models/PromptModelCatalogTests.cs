namespace Markwardt.LiveAi.Tests.Unit.Models;

public sealed class PromptModelCatalogTests
{
    private PromptModel Model(string id, string? resolved = null, string[]? efforts = null, string? name = null)
        => new() { Id = id, ResolvedId = resolved, Name = name, Settings = efforts is null ? [] : [PromptModelSetting.Choose("effort", "Effort", efforts)] };

    private IReadOnlyList<PromptModel> Claude()
        =>
        [
            Model("opus", "claude-opus-5-6", ["low", "medium", "high", "xhigh", "max"]),
            Model("fable", "claude-fable-5-2", ["low", "max"]),
            Model("haiku", "claude-haiku-5-5"),
            Model("claude-opus-5-5", efforts: ["low", "high"]),
            Model("claude-opus-5-6", efforts: ["low"]),
            Model("claude-opus-4-6", efforts: ["low", "max"]),
            Model("claude-opus-5"),
            Model("claude-haiku-4-5-20251001"),
            Model("claude-mythos-1"),
            Model("claude-mythos-2")
        ];

    [Fact]
    public void ToChoices_OfClaude_PutsThePinnedVersionsUnderTheirAliasWithTheStrongestFirst()
    {
        IReadOnlyList<PromptModelChoice> choices = Claude().ToChoices(PromptProvider.Claude);

        Assert.Equal(["fable", "opus", "haiku", "mythos"], choices.Select(choice => choice.Id));
        PromptModelChoice opus = choices[1];
        Assert.Equal(("Opus", "opus", "5.6"), (opus.Name, opus.Latest.ModelId, opus.Latest.Number));
        Assert.Equal(["5.6", "5.5", "5", "4.6"], opus.Versions.Select(version => version.Number));
        Assert.Equal(["claude-opus-5-6", "claude-opus-5-5", "claude-opus-5", "claude-opus-4-6"], opus.Versions.Select(version => version.ModelId));
        Assert.Equal(["low", "medium", "high", "xhigh", "max"], opus.Versions[0].Efforts);
        Assert.Equal(["5.5", "4.5"], choices[2].Versions.Select(version => version.Number));
        Assert.Equal("claude-mythos-2", choices[3].Latest.ModelId);
    }

    [Fact]
    public void ToChoices_OfCodex_GroupsTheFamiliesAndKeepsTheOtherModelsAsThemselves()
    {
        IReadOnlyList<PromptModel> models = [Model("gpt-6-luna"), Model("gpt-5.6-sol"), Model("gpt-6.2-sol"), Model("gpt-5.6-luna"), Model("gpt-5.5", name: "GPT-5.5"), Model("gpt-6.3-astra"), Model("gpt-5.1-codex-max")];

        IReadOnlyList<PromptModelChoice> choices = models.ToChoices(PromptProvider.Codex);

        Assert.Equal(["sol", "astra", "gpt-5.1-codex-max", "luna", "gpt-5.5"], choices.Select(choice => choice.Id));
        Assert.Equal(("gpt-6.2-sol", "6.2"), (choices[0].Latest.ModelId, choices[0].Latest.Number));
        Assert.Equal(["6", "5.6"], choices[3].Versions.Select(version => version.Number));
        Assert.Equal("GPT-5.5", choices[4].Name);
        Assert.Empty(choices[4].Versions);
    }

    [Fact]
    public void ToChoices_OfALocalServer_KeepsItsModelsInItsOrderAndLeavesOutThoseThatCannotCallTools()
    {
        IReadOnlyList<PromptModel> models = [Model("ollama/small", efforts: ["low"]), new() { Id = "ollama/embed", CallsTools = false }, Model("ollama/big-max")];

        IReadOnlyList<PromptModelChoice> choices = models.ToChoices(PromptProvider.Local);

        Assert.Equal(["ollama/small", "ollama/big-max"], choices.Select(choice => choice.Id));
        Assert.Equal(["low"], choices[0].Latest.Efforts);
        Assert.Null(choices[0].Latest.Number);
    }

    [Theory]
    [InlineData("opus", "opus", null)]
    [InlineData("OPUS", "opus", null)]
    [InlineData("claude-opus-4-6", "opus", "4.6")]
    [InlineData("claude-opus-5-6", "opus", "5.6")]
    public void Named_FindsAModelByItsNameOrByAVersionsIdentifier(string name, string id, string? version)
    {
        (PromptModelChoice Choice, PromptModelVersion? Version)? found = Claude().ToChoices(PromptProvider.Claude).Named(name);

        Assert.Equal((id, version), (found?.Choice.Id, found?.Version?.Number));
    }

    [Fact]
    public void Named_OfAnUnknownName_FindsNothing()
        => Assert.Null(Claude().ToChoices(PromptProvider.Claude).Named("gpt"));

    [Theory]
    [InlineData("gemma4:26b")]
    [InlineData("ollama/gemma4:26b")]
    public void Named_OfALocalModel_TakesItWithOrWithoutItsProvider(string name)
    {
        IReadOnlyList<PromptModel> models = [Model("ollama/gemma4:26b", name: "gemma4:26b")];

        Assert.Equal("ollama/gemma4:26b", models.ToChoices(PromptProvider.Local).Named(name)?.Choice.Id);
    }

    [Theory]
    [InlineData("5.10", "5.9", 1)]
    [InlineData("6", "5.6", 1)]
    [InlineData("5", "5.0", 0)]
    [InlineData("4.6", "5", -1)]
    public void CompareVersion_ComparesPartByPart(string version, string other, int expected)
        => Assert.Equal(expected, version.CompareVersion(other));

    [Theory]
    [InlineData("high", "high")]
    [InlineData("ULTRA", "max")]
    [InlineData("xhigh", "high")]
    [InlineData("minimal", "low")]
    [InlineData("unheard", "medium")]
    public void SettingsFor_ALevelByName_TakesItElseTheNextOneDownElseTheLowest(string asked, string expected)
        => Assert.Equal(expected, Model("m", efforts: ["low", "medium", "high", "max"]).SettingsFor(asked)["effort"]);

    [Fact]
    public void SettingsFor_ALevelByNameOnAModelWithoutEffort_GivesNone()
        => Assert.Empty(Model("m").SettingsFor("high"));
}
