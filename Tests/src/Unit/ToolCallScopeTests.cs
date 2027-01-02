namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ToolCallScopeTests
{
    private readonly Mock<IPromptPlace> place = new();

    private async Task<string> Waiting()
    {
        ToolCallScope.Waits();
        await Task.Yield();
        ToolCallScope.Waits();
        return "done";
    }

    private void Lent(Times times)
    {
        place.Verify(mock => mock.Lend(), times);
        place.Verify(mock => mock.Return(It.IsAny<CancellationToken>()), times);
    }

    [Fact]
    public async Task ACallThatWaits_LendsThePlaceOnceAndHasItBackBeforeItAnswers()
    {
        TaskCompletionSource back = new();
        place.Setup(mock => mock.Return(It.IsAny<CancellationToken>())).Returns(back.Task);

        Task<string> call = ToolCallScope.Run(place.Object, Waiting, null);
        await Task.Delay(50);
        Assert.False(call.IsCompleted);
        back.SetResult();

        Assert.Equal("done", await call);
        Lent(Times.Once());
    }

    [Fact]
    public async Task ACallThatFails_HasThePlaceBackToo()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => ToolCallScope.Run<string>(place.Object, async () =>
        {
            await Waiting();
            throw new InvalidOperationException("broke");
        }, null));

        Lent(Times.Once());
    }

    [Fact]
    public async Task ACallThatDoesNotWait_KeepsThePlace()
    {
        await ToolCallScope.Run(place.Object, () => Task.FromResult("done"), null);

        Lent(Times.Never());
    }

    [Fact]
    public async Task WorkThatGoesOnInTheBackground_LendsNothing()
    {
        TaskCompletionSource over = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task left = Task.CompletedTask;
        Task late = Task.CompletedTask;

        await ToolCallScope.Run(place.Object, () =>
        {
            left = Task.Run(async () =>
            {
                ToolCallScope.Leave("task-1");
                await Waiting();
            });
            late = Task.Run(async () =>
            {
                await over.Task;
                await Waiting();
            });
            return left.ContinueWith(static _ => "done", TaskScheduler.Default);
        }, null);
        over.SetResult();
        await late;

        Lent(Times.Never());
    }

    [Fact]
    public async Task WorkStartedByACall_KnowsTheCallAlsoInTheBackground()
    {
        string? id = null;

        ToolOrigin? origin = await ToolCallScope.Run(null, () => Task.Run(() =>
        {
            ToolCallScope.Leave("task-3");
            return ToolCallScope.Origin;
        }), () => id);
        id = "call-1";

        Assert.Equal("task-3", origin?.TaskId);
        Assert.Equal("call-1", origin?.CallId);
    }

    [Fact]
    public async Task OutsideOfACall_NothingHappens()
    {
        Assert.Equal("done", await Waiting());
        Assert.Equal("done", await ToolCallScope.Run(null, Waiting, null));
    }
}
