namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptRetryBudgetTests
{
    private readonly ManualTime time = new();

    private readonly List<PromptFailure> expired = [];

    private IPromptRetryBudget Budget(bool fromLatest = false)
        => new PromptRetryBudget(time, TimeSpan.FromMinutes(10), fromLatest, expired.Add);

    private PromptFailure Failure(string message)
        => new() { Kind = PromptFailureKind.Overloaded, Message = message };

    private void Pass(int minutes)
        => time.Advance(TimeSpan.FromMinutes(minutes));

    [Fact]
    public void TheTimeIsCountedFromTheFirstRetry()
    {
        using IPromptRetryBudget budget = Budget();
        budget.Retried(Failure("first"));
        Pass(9);
        budget.Retried(Failure("latest"));

        Pass(1);

        PromptFailure failure = Assert.Single(expired);
        Assert.Equal(("Retried for 10 minutes without success. latest", PromptFailureKind.Overloaded), (failure.Message, failure.Kind));
    }

    [Fact]
    public void TheTimeCanBeCountedFromTheLatestRetry()
    {
        using IPromptRetryBudget budget = Budget(true);
        budget.Retried(Failure("first"));
        Pass(9);
        budget.Retried(Failure("latest"));

        Pass(9);
        Assert.Empty(expired);
        Pass(1);

        Assert.Single(expired);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAnswerEndsTheRetryingAndTheNextRetryStartsOver(bool fromLatest)
    {
        using IPromptRetryBudget budget = Budget(fromLatest);
        budget.Retried(Failure("first"));
        Pass(9);
        budget.Progressed();
        Pass(5);
        budget.Retried(Failure("again"));
        Pass(9);

        Assert.Empty(expired);
        Pass(1);
        Assert.Single(expired);
    }

    [Fact]
    public void ADisposedBudgetNeverExpires()
    {
        IPromptRetryBudget budget = Budget();
        budget.Retried(Failure("first"));

        budget.Dispose();
        Pass(20);

        Assert.Empty(expired);
    }
}
