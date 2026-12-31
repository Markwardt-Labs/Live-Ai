namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptLimitTests
{
    private readonly IPromptLimit limit = new PromptLimit();

    private readonly DateTimeOffset reset = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private PromptEngineEvent Limited(bool reached)
        => new() { Kind = PromptEngineEventKind.Limited, Failure = reached ? new PromptFailure { Kind = PromptFailureKind.UsageLimit, Message = "reached", ResetsAt = reset } : null };

    private PromptEngineEvent Failed(PromptFailureKind kind)
        => new() { Kind = PromptEngineEventKind.Failed, Failure = new PromptFailure { Kind = kind, Message = "no", IsRetryable = true } };

    [Fact]
    public void ARateLimitAfterAReachedLimitIsAUsageLimit()
    {
        Assert.Null(limit.Apply(Limited(true)));

        PromptFailure failure = limit.Apply(Failed(PromptFailureKind.RateLimit))!.Cause;

        Assert.Equal((PromptFailureKind.UsageLimit, false, reset, "no"), (failure.Kind, failure.IsRetryable, failure.ResetsAt, failure.Message));
    }

    [Fact]
    public void ARetryForARateLimitAfterAReachedLimitIsForAUsageLimit()
    {
        limit.Apply(Limited(true));
        PromptEngineEvent retry = new() { Kind = PromptEngineEventKind.Event, Event = new PromptRetryEvent { Attempt = 1, Failure = new PromptFailure { Kind = PromptFailureKind.RateLimit, Message = "no" } } };

        PromptRetryEvent told = Assert.IsType<PromptRetryEvent>(limit.Apply(retry)!.Event);

        Assert.Equal((PromptFailureKind.UsageLimit, reset), (told.Failure.Kind, told.Failure.ResetsAt));
    }

    [Fact]
    public void OtherFailuresAndLimitsThatAreNotReachedAreLeftAsTheyAre()
    {
        Assert.Equal(PromptFailureKind.RateLimit, limit.Apply(Failed(PromptFailureKind.RateLimit))!.Cause.Kind);
        limit.Apply(Limited(true));
        Assert.Equal(PromptFailureKind.Overloaded, limit.Apply(Failed(PromptFailureKind.Overloaded))!.Cause.Kind);
        limit.Apply(Limited(false));
        Assert.Equal(PromptFailureKind.RateLimit, limit.Apply(Failed(PromptFailureKind.RateLimit))!.Cause.Kind);
    }
}
