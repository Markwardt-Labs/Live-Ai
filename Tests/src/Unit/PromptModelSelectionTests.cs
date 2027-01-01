namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptModelSelectionTests
{
    private readonly Mock<IPromptEngine> engine = new();

    private IReadOnlyList<PromptModel> listed =
    [
        new PromptModel { Id = "opus", ResolvedId = "claude-opus-5-6", Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "high", "max"])] },
        new PromptModel { Id = "sonnet", ResolvedId = "claude-sonnet-5-6", Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "high"])] },
        new PromptModel { Id = "claude-opus-5-5", Settings = [PromptModelSetting.Choose("effort", "Effort", ["low"])] }
    ];

    public PromptModelSelectionTests()
    {
        engine.SetupGet(mock => mock.Identifier).Returns("Fake");
        engine.SetupGet(mock => mock.Provider).Returns(PromptProvider.Claude);
        engine.SetupGet(mock => mock.FallbackModels).Returns([new PromptModel { Id = "sonnet", Settings = [] }]);
        engine.Setup(mock => mock.GetModels(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => listed);
    }

    private PromptToolService Subject()
        => new(engine.Object, Mock.Of<IPromptSessionStore>(), Mock.Of<IPromptSessionOpener>(), Mock.Of<ITurnRunner>());

    [Fact]
    public async Task Select_OfAModelByName_RunsItsLatestAndSaysWhichVersionThatIs()
    {
        PromptModelSelection selection = await Subject().Select(new PromptModelRequest { Model = PromptModelTarget.Named("opus"), Effort = PromptEffortTarget.Named("xhigh") });

        Assert.Equal(("opus", "high"), (selection.Model.Id, selection.Settings["effort"]));
        Assert.Equal(("opus", "Opus", "5.6"), (selection.Latest, selection.LatestName, selection.LatestVersion));
        Assert.Empty(selection.Notes);
    }

    [Fact]
    public async Task Select_OfAnOlderVersion_RunsItWithoutAskingForTheLatest()
    {
        PromptModelSelection selection = await Subject().Select(new PromptModelRequest { Model = PromptModelTarget.Named("opus", "5.5") });

        Assert.Equal(("claude-opus-5-5", "low"), (selection.Model.Id, selection.Settings["effort"]));
        Assert.Null(selection.Latest);
    }

    [Fact]
    public async Task Select_OfTheVersionTheAliasStandsFor_PinsItWithTheSettingsOfTheAlias()
    {
        PromptModelSelection selection = await Subject().Select(new PromptModelRequest { Model = PromptModelTarget.Named("opus", "5.6"), Effort = PromptEffortTarget.Named("max") });

        Assert.Equal(("claude-opus-5-6", "max"), (selection.Model.Id, selection.Settings["effort"]));
    }

    [Fact]
    public async Task Select_OfAVersionThatIsGone_RunsTheLatestAndSaysSo()
    {
        PromptModelSelection selection = await Subject().Select(new PromptModelRequest { Model = PromptModelTarget.Named("opus", "4.1") });

        Assert.Equal("opus", selection.Model.Id);
        Assert.Equal(["Opus 4.1 is not offered any more, so the latest Opus (5.6) is used."], selection.Notes);
    }

    [Fact]
    public async Task Select_OfAModelThatIsGone_RunsTheOneForTheCapabilityAndSaysSo()
    {
        PromptModelSelection selection = await Subject().Select(new PromptModelRequest { Model = PromptModelTarget.Named("ghost", fallback: PromptCapability.Strong) });

        Assert.Equal("opus", selection.Model.Id);
        Assert.Equal(["The model 'ghost' is not offered any more, so opus is used."], selection.Notes);
    }

    [Fact]
    public async Task Select_OfACapabilityTheSetupNamesAModelFor_RunsThatModel()
    {
        engine.SetupGet(mock => mock.PreferredModels).Returns(PromptCapabilityModels.All("claude-opus-5-5"));

        PromptModelSelection selection = await Subject().Select(new PromptModelRequest { Model = PromptCapability.Fast });

        Assert.Equal("claude-opus-5-5", selection.Model.Id);
        Assert.Empty(selection.Notes);
    }

    [Fact]
    public async Task Select_WhenTheModelTheSetupNamesIsNotOffered_PicksForTheCapabilityAndSaysSo()
    {
        engine.SetupGet(mock => mock.PreferredModels).Returns(PromptCapabilityModels.All("ghost"));

        PromptModelSelection selection = await Subject().Select(new PromptModelRequest { Model = PromptCapability.Balanced });

        Assert.Equal("sonnet", selection.Model.Id);
        Assert.Equal(["The model 'ghost' set for Balanced capability is not offered, so sonnet is used."], selection.Notes);
    }

    [Fact]
    public async Task Select_WhileTheToolCannotBeAsked_DoesNotClaimALatestVersion()
    {
        listed = [];

        PromptModelSelection selection = await Subject().Select(new PromptModelRequest { Model = PromptModelTarget.Named("sonnet") });

        Assert.Equal("sonnet", selection.Model.Id);
        Assert.Null(selection.Latest);
    }

    [Fact]
    public async Task ListModels_GroupsWhatTheToolListsAndFallsBackToTheKnownOnes()
    {
        Assert.Equal(["opus", "sonnet"], (await Subject().ListModels()).Models.Select(choice => choice.Id));

        listed = [];

        Assert.Equal(["sonnet"], (await Subject().ListModels()).Models.Select(choice => choice.Id));
    }

    [Fact]
    public async Task ListModels_SaysWhetherTheToolListedThem()
    {
        Mock<IPromptEngine> engine = new();
        engine.Setup(tool => tool.FallbackModels).Returns([new PromptModel { Id = "opus", Name = "Opus" }]);
        engine.SetupSequence(tool => tool.GetModels(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync([]).ReturnsAsync([new PromptModel { Id = "fable", Name = "Fable" }]);
        PromptToolService service = TestServices.Make(engine.Object);

        PromptModelList built = await service.ListModels();
        PromptModelList listed = await service.ListModels();

        Assert.Equal((false, "opus"), (built.IsFromTool, Assert.Single(built.Models).Id));
        Assert.Equal((true, "fable"), (listed.IsFromTool, Assert.Single(listed.Models).Id));
    }
}
