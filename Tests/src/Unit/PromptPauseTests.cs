namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptPauseTests
{
    private readonly ManualTime time = new();

    private DateTimeOffset Now => time.GetUtcNow();

    [Fact]
    public void Failed_AUsageLimit_PausesUntilItResets()
    {
        PromptPause pause = new(time: time);

        Assert.Null(pause.Until);
        Assert.True(pause.Failed(Failure(PromptFailureKind.UsageLimit, Now.AddHours(3))));
        Assert.Equal(Now.AddHours(3), pause.Until);

        time.Advance(TimeSpan.FromHours(3));
        Assert.Null(pause.Until);
    }

    [Fact]
    public void Failed_InARow_WaitsLongerEachTimeUpToTheLongest()
    {
        PromptPause pause = new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), time);

        foreach (int seconds in (int[])[10, 20, 30, 30])
        {
            pause.Failed(Failure(PromptFailureKind.Overloaded));
            pause.Failed(Failure(PromptFailureKind.Connection));
            Assert.Equal(Now.AddSeconds(seconds), pause.Until);
            time.Advance(TimeSpan.FromSeconds(seconds));
        }

        pause.Succeeded();
        pause.Failed(Failure(PromptFailureKind.RateLimit));
        Assert.Equal(Now.AddSeconds(10), pause.Until);
    }

    [Theory]
    [InlineData(PromptFailureKind.Authentication)]
    [InlineData(PromptFailureKind.Refused)]
    [InlineData(PromptFailureKind.ContextFull)]
    public void Failed_WhereWaitingDoesNotHelp_DoesNotPause(PromptFailureKind kind)
    {
        PromptPause pause = new(time: time);

        Assert.False(pause.Failed(Failure(kind)));
        Assert.Null(pause.Until);
    }

    [Fact]
    public async Task Wait_EndsWithThePause_AlsoWhenThatGotLonger()
    {
        PromptPause pause = new(time: time);
        await pause.Wait();
        pause.Failed(Failure(PromptFailureKind.Connection));
        Task waiting = pause.Wait();

        pause.Failed(Failure(PromptFailureKind.UsageLimit, Now.AddHours(1)));
        time.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(50);
        Assert.False(waiting.IsCompleted);

        pause.Succeeded();
        await waiting;
    }

    [Fact]
    public async Task Wait_CanBeCancelled()
    {
        PromptPause pause = new(time: time);
        pause.Failed(Failure(PromptFailureKind.Connection));
        using CancellationTokenSource stop = new();
        Task waiting = pause.Wait(stop.Token);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    private PromptFailure Failure(PromptFailureKind kind, DateTimeOffset? resets = null)
        => new() { Kind = kind, Message = "no", ResetsAt = resets };
}
