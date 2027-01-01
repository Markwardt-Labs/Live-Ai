namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptAnswersTests
{
    private readonly JsonElement schema = JsonDocument.Parse("""{"type":"object","properties":{"ok":{"type":"boolean"}},"required":["ok"]}""").RootElement;

    private readonly PromptAnswers answers = new();

    private Task<string> Respond(string id, string answer)
        => answers.Tool.Run(JsonDocument.Parse($$"""{"request_id":"{{id}}","answer":{{answer}}}""").RootElement, CancellationToken.None);

    [Fact]
    public async Task ARequest_IsAnsweredThroughTheTool()
    {
        PromptPendingAnswer asked = answers.Ask("how many?", null);

        await Respond(asked.Id, "\"three\"");

        Assert.Equal("three", await asked.Answer);
        Assert.Contains(asked.Id, asked.Text, StringComparison.Ordinal);
        Assert.Contains("how many?", asked.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"yes\"")]
    [InlineData("{}")]
    public async Task AnAnswerThatDoesNotFitTheSchema_IsRefusedAndTheRequestStillWaits(string wrong)
    {
        PromptPendingAnswer asked = answers.Ask("ok?", schema);

        await Assert.ThrowsAsync<ArgumentException>(() => Respond(asked.Id, wrong));
        Assert.False(asked.Answer.IsCompleted);
        await Respond(asked.Id, """{"ok":true}""");

        Assert.Equal("""{"ok":true}""", await asked.Answer);
    }

    [Fact]
    public async Task AForgottenRequest_TakesNoAnswer()
    {
        PromptPendingAnswer asked = answers.Ask("ok?", null);
        Assert.True(answers.IsWaiting(asked.Id));

        answers.Forget(asked.Id);

        Assert.False(answers.IsWaiting(asked.Id));
        await Assert.ThrowsAsync<ArgumentException>(() => Respond(asked.Id, "1"));
    }

    [Fact]
    public async Task Failing_ReachesTheRequestsThatHaveNoAnswerYet()
    {
        PromptPendingAnswer answered = answers.Ask("one", null);
        PromptPendingAnswer failed = answers.Ask("two", null);
        PromptPendingAnswer left = answers.Ask("three", null);
        await Respond(answered.Id, "1");

        answers.Fail(failed.Id, new InvalidOperationException("no"));
        answers.FailAll(new ObjectDisposedException("session"));

        Assert.Equal("1", await answered.Answer);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failed.Answer);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => left.Answer);
    }
}
