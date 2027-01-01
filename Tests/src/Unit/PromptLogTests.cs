namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptLogTests
{
    [Fact]
    public void WorkFailed_ByAnAnswerInTheWrongForm_LeavesOutTheWordsOfTheAnswer()
    {
        ListLogger logger = new();
        PromptLog log = new(logger);

        log.WorkFailed("one", PromptException.BadOutput("The property 'secret-word' is not allowed.", "secret-word"));
        log.WorkFailed("two", new PromptException(PromptFailureKind.Connection, "The network is down."));

        Assert.DoesNotContain("secret-word", string.Join("\n", logger.Entries), StringComparison.Ordinal);
        Assert.Contains("one", logger.Entries[0].ToString(), StringComparison.Ordinal);
        Assert.Contains("two", logger.Entries[1].ToString(), StringComparison.Ordinal);
    }
}
