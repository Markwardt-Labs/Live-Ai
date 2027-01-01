namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptPlacesTests
{
    private readonly List<int> waits = [];

    private readonly PromptPlaces places;

    private int limit = 1;

    public PromptPlacesTests()
        => places = new PromptPlaces(() => limit);

    private IPromptPlace Enter()
        => places.Enter(waits.Add);

    [Fact]
    public void Places_AreGivenInTheOrderTheyWereAskedForAndTellHowManyComeBefore()
    {
        IPromptPlace first = Enter();
        IPromptPlace second = Enter();
        IPromptPlace third = Enter();
        Assert.Equal((true, false, false), (first.Ready.IsCompleted, second.Ready.IsCompleted, third.Ready.IsCompleted));
        Assert.Equal([0, 1], waits);

        first.Dispose();
        first.Dispose();

        Assert.Equal((true, false), (second.Ready.IsCompleted, third.Ready.IsCompleted));
    }

    [Fact]
    public void APromptThatLeavesWhileItWaits_TakesNoPlace()
    {
        IPromptPlace first = Enter();
        IPromptPlace second = Enter();
        IPromptPlace third = Enter();

        second.Dispose();
        Assert.False(third.Ready.IsCompleted);
        first.Dispose();
        Assert.True(third.Ready.IsCompleted);
        third.Dispose();

        Assert.True(Enter().Ready.IsCompleted);
    }

    [Fact]
    public async Task APlaceThatWasLent_ComesBackAheadOfPromptsThatWaitedLonger()
    {
        IPromptPlace first = Enter();
        IPromptPlace second = Enter();
        IPromptPlace third = Enter();
        first.Lend();
        Assert.True(second.Ready.IsCompleted);

        Task back = first.Return();
        Assert.False(back.IsCompleted);
        IPromptPlace fourth = Enter();
        Assert.Equal([0, 1, 0, 2], waits);
        second.Dispose();
        await back.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((false, false), (third.Ready.IsCompleted, fourth.Ready.IsCompleted));
        first.Dispose();
        Assert.Equal((true, false), (third.Ready.IsCompleted, fourth.Ready.IsCompleted));
    }

    [Fact]
    public void APlaceNobodyTook_IsBackAtOnce()
    {
        IPromptPlace first = Enter();

        first.Lend();
        Task back = first.Return();

        Assert.True(back.IsCompletedSuccessfully);
        Assert.Empty(waits);
        Assert.False(Enter().Ready.IsCompleted);
    }

    [Fact]
    public async Task APlaceThatSeveralToolsLend_IsTakenBackWhenTheLastOfThemHasWaited()
    {
        IPromptPlace first = Enter();
        first.Lend();
        first.Lend();
        IPromptPlace second = Enter();
        Assert.True(second.Ready.IsCompleted);

        Assert.True(first.Return().IsCompleted);
        second.Dispose();
        IPromptPlace third = Enter();
        Assert.True(third.Ready.IsCompleted);
        Task back = first.Return();

        Assert.False(back.IsCompleted);
        third.Dispose();
        await back.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ALoanWhileAnotherToolWaitsToHaveThePlaceBack_LetsThatToolAnswer()
    {
        IPromptPlace first = Enter();
        first.Lend();
        IPromptPlace second = Enter();
        Task back = first.Return();

        first.Lend();
        await back.WaitAsync(TimeSpan.FromSeconds(10));
        second.Dispose();
        IPromptPlace third = Enter();

        Assert.True(third.Ready.IsCompleted);
        third.Dispose();
        Assert.True(first.Return().IsCompleted);
        Assert.False(Enter().Ready.IsCompleted);
    }

    [Fact]
    public async Task AToolThatGivesUpWaitingForThePlace_LeavesThePromptInLine()
    {
        using CancellationTokenSource cancellation = new();
        IPromptPlace first = Enter();
        first.Lend();
        IPromptPlace second = Enter();
        Task back = first.Return(cancellation.Token);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => back);
        IPromptPlace third = Enter();
        second.Dispose();

        Assert.False(third.Ready.IsCompleted);
        first.Dispose();
        Assert.True(third.Ready.IsCompleted);
    }

    [Fact]
    public async Task APromptThatIsOver_KeepsNoToolWaitingAndNoPlace()
    {
        IPromptPlace first = Enter();
        first.Lend();
        IPromptPlace second = Enter();
        Task back = first.Return();

        first.Dispose();
        await back.WaitAsync(TimeSpan.FromSeconds(10));
        first.Lend();
        Assert.True(first.Return().IsCompleted);
        second.Dispose();

        Assert.True(Enter().Ready.IsCompleted);
        Assert.False(Enter().Ready.IsCompleted);
    }

    [Fact]
    public void ALimitThatIsRaised_HoldsFromTheNextPromptOn()
    {
        IPromptPlace first = Enter();
        IPromptPlace second = Enter();
        IPromptPlace third = Enter();

        limit = 3;
        IPromptPlace fourth = Enter();

        Assert.Equal((true, true, false), (second.Ready.IsCompleted, third.Ready.IsCompleted, fourth.Ready.IsCompleted));
        limit = 1;
        first.Dispose();
        second.Dispose();
        Assert.False(fourth.Ready.IsCompleted);
        third.Dispose();
        Assert.True(fourth.Ready.IsCompleted);
    }

    [Fact]
    public async Task ManyPromptsThatLendAndReturn_NeverExceedTheLimitAndAllEnd()
    {
        limit = 2;
        int running = 0;
        int most = 0;

        void Count(int change)
        {
            int now = Interlocked.Add(ref running, change);

            lock (waits)
            {
                most = Math.Max(most, now);
            }
        }

        async Task Prompt()
        {
            using IPromptPlace place = places.Enter(_ => { });
            await place.Ready;
            Count(1);

            for (int call = 0; call < 20; call++)
            {
                await Task.Yield();
                Count(-1);
                place.Lend();
                await Task.Yield();
                await place.Return();
                Count(1);
            }

            Count(-1);
        }

        await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(Prompt))).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.InRange(most, 1, 2);
        Assert.True(Enter().Ready.IsCompleted);
    }
}
