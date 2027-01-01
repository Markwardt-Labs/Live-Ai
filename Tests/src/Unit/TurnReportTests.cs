namespace Markwardt.LiveAi.Tests.Unit;

public sealed class TurnReportTests
{
    private readonly TurnReport report = new();

    private readonly PromptFailure failure = new() { Kind = PromptFailureKind.Overloaded, Message = "too much", IsRetryable = true };

    [Fact]
    public void Failed_TellsWhatWasUsedBeforeTheFailure()
    {
        report.Add(new PromptUsage { InputTokens = 1, CachedInputTokens = 2, OutputTokens = 3 });
        report.Add(new PromptUsage { InputTokens = 10 });

        IReadOnlyList<PromptEngineEvent> events = report.Failed(failure);

        Assert.Equal(new PromptUsage { InputTokens = 11, CachedInputTokens = 2, OutputTokens = 3 }, Assert.IsType<PromptUsageEvent>(events[0].Event).Usage);
        Assert.Equal((PromptEngineEventKind.Failed, "too much", failure), (events[1].Kind, events[1].Text, events[1].Cause));
    }

    [Fact]
    public void Failed_WhenNothingWasUsed_TellsOnlyTheFailure()
        => Assert.Equal(PromptEngineEventKind.Failed, Assert.Single(report.Failed(failure)).Kind);

    [Fact]
    public void Finished_TellsTheUsageAlsoWhenItIsNothing()
    {
        report.Add(new PromptUsage { InputTokens = 1 });
        report.Begin();

        IReadOnlyList<PromptEngineEvent> events = report.Finished();

        Assert.Equal(new PromptUsage(), Assert.IsType<PromptUsageEvent>(events[0].Event).Usage);
        Assert.Equal(PromptEngineEventKind.Finished, events[1].Kind);
    }
}
