namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptProviderRouteTests
{
    private readonly ManualTime time = new();

    private readonly Mock<IPromptToolService> service = new();

    private readonly PromptRoute first;

    public PromptProviderRouteTests()
    {
        first = Route(PromptProvider.Claude, service, "key-one");
        Offers(service, "note");
    }

    private PromptRoute Route(PromptProvider provider, Mock<IPromptToolService> owner, string? key)
    {
        Mock<IPromptEngine> engine = new();
        engine.SetupGet(mock => mock.Provider).Returns(provider);
        engine.SetupGet(mock => mock.Identifier).Returns(provider.ToString());
        owner.SetupGet(mock => mock.Engine).Returns(engine.Object);
        return new PromptRoute(engine.Object, owner.Object, key);
    }

    private void Offers(Mock<IPromptToolService> owner, params string[] notes)
        => owner.Setup(mock => mock.Select(It.IsAny<PromptModelRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptModelSelection { Model = TestModels.Model, Settings = new Dictionary<string, string>(), Notes = notes });

    [Fact]
    public async Task Select_AsksOnceForTheSameRequestAndSaysANoteOnce()
    {
        PromptProviderRoute route = new(first, time);

        PromptModelSelection? made = await route.Select(new PromptModelRequest());
        PromptModelSelection? again = await route.Select(new PromptModelRequest());
        PromptModelSelection? other = await route.Select(new PromptModelRequest { Effort = PromptEffort.Low });

        Assert.Equal(["note"], made!.Notes);
        Assert.Null(again);
        Assert.Empty(other!.Notes);
        service.Verify(mock => mock.Select(It.IsAny<PromptModelRequest>(), "key-one", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Replace_ChangesAllOfTheRouteAndChoosesTheModelThereAgain()
    {
        Mock<IPromptToolService> second = new();
        PromptRoute next = Route(PromptProvider.Codex, second, "key-two");
        Offers(second, "note");
        PromptProviderRoute route = new(first, time);
        await route.Select(new PromptModelRequest());
        PromptRoute read = route.Current;

        route.Replace(next);
        PromptModelSelection? made = await route.Select(new PromptModelRequest());

        Assert.Same(first, read);
        Assert.Same(next, route.Current);
        Assert.Equal(["note"], made!.Notes);
        second.Verify(mock => mock.Select(It.IsAny<PromptModelRequest>(), "key-two", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Of_ASegmentOfAnotherProvider_GivesItsOwnEngineServiceAndKey()
    {
        Mock<IPromptToolService> second = new();
        PromptRoute other = Route(PromptProvider.Codex, second, "key-two");
        PromptSetup setup = new CodexSetup();
        service.Setup(mock => mock.Route(setup, PromptEnvironmentParts.None)).Returns(new PromptHelperRoute(second.Object, setup, "key-two"));

        Assert.Equal(other, first.Of(new PromptSegment { Provider = PromptProvider.Codex, Setup = setup }));
        Assert.Same(first, first.Of(new PromptSegment { Provider = PromptProvider.Claude }));
        Assert.Throws<PromptException>(() => first.Of(new PromptSegment { Provider = PromptProvider.Codex }));
    }

    [Fact]
    public void Of_ARouteThatCannotRun_ThrowsButItsConversationCanBeWorkedWith()
    {
        Mock<IPromptToolService> second = new();
        PromptRoute other = Route(PromptProvider.Codex, second, null);
        PromptSegment segment = new() { Provider = PromptProvider.Codex, Setup = new CodexSetup() };
        service.Setup(mock => mock.Route(segment.Setup, PromptEnvironmentParts.None)).Returns(new PromptHelperRoute(second.Object, segment.Setup, null, Problem: new PromptFailure { Kind = PromptFailureKind.Unknown, Message = "The key is gone." }));

        Assert.Contains("The key is gone.", Assert.Throws<PromptException>(() => first.Of(segment)).Message, StringComparison.Ordinal);
        Assert.Same(other.Engine, first.EngineOf(segment));
    }

    [Fact]
    public void ToString_HidesTheKey()
        => Assert.DoesNotContain("key-one", first.ToString(), StringComparison.Ordinal);
}
