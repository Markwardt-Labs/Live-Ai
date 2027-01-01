namespace Markwardt.LiveAi.Tests.Unit;

public sealed class GeneratedJsonTests
{
    private readonly FakePromptSession session = new();

    private async Task Idle()
    {
        for (int attempt = 0; attempt < 500 && session.State != PromptSessionState.Waiting; attempt++)
        {
            await Task.Delay(10);
        }
    }

    [Fact]
    public void TheSchemasAreThoseMadeByReflection()
    {
        Assert.Equal(PromptJson.Schema(PromptJson.Reflected<Question>()).GetRawText(), PromptJson.Schema(PromptJson.Unified(GeneratedJson.Default.Question)).GetRawText());
        Assert.Equal(PromptJson.Output(PromptJson.Reflected<Answer>()).Schema.GetRawText(), PromptJson.Output(PromptJson.Unified(GeneratedJson.Default.Answer)).Schema.GetRawText());
        Assert.Equal(PromptJson.Output(PromptJson.Reflected<List<string>>()).Schema.GetRawText(), PromptJson.Output(PromptJson.Unified(GeneratedJson.Default.ListString)).Schema.GetRawText());
        Assert.Equal(PromptJson.Output(PromptJson.Reflected<Level?>()).Schema.GetRawText(), PromptJson.Output(PromptJson.Unified(GeneratedJson.Default.NullableLevel)).Schema.GetRawText());
    }

    [Fact]
    public async Task ARequest_WritesItsInputAndReadsItsAnswerWithTheLibrarysOptions()
    {
        session.Reply(new Answer("fine", 3)).Reply("""{"value":["a"]}""");

        Assert.Equal(new Answer("fine", 3), await session.Request(new Question("rate", ["a"], Level.Low), GeneratedJson.Default.Question, GeneratedJson.Default.Answer));
        Assert.Equal(["a"], await session.Request("list them", GeneratedJson.Default.ListString));

        Assert.Equal(["""{"task":"rate","items":["a"],"level":"Low"}""", "list them"], session.Prompts.Select(prompt => prompt.Text));
    }

    [Fact]
    public async Task Send_WritesItsInput()
    {
        session.Reply("ok").Reply("ok");

        await session.Send(new Question("rate", [], Level.High), GeneratedJson.Default.Question);
        await Idle();
        await session.Send("as it is", GeneratedJson.Default.String);
        await Idle();

        Assert.Equal(["""{"task":"rate","items":[],"level":"High"}""", "as it is"], session.Prompts.Select(prompt => prompt.Text));
    }

    [Fact]
    public async Task ATokenAlone_IsTakenByEveryCall()
    {
        CancellationToken cancelled = new(true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Request("a", cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Request<Answer>("a", cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Request<Question, Answer>(new Question("a", [], Level.Low), cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Request("a", GeneratedJson.Default.Answer, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Request(new Question("a", [], Level.Low), GeneratedJson.Default.Question, GeneratedJson.Default.Answer, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Send("a", cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Send(new Question("a", [], Level.Low), cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Send(new Question("a", [], Level.Low), GeneratedJson.Default.Question, cancelled));

        Assert.Empty(session.Prompts);
    }

    [Fact]
    public async Task ATool_ReadsItsInputAndWritesItsOutput()
    {
        PromptTool tool = PromptTool.Create("rate", "r", GeneratedJson.Default.Question, GeneratedJson.Default.Answer, (input, _) => Task.FromResult(new Answer(input.Task, 1)));
        PromptTool still = PromptTool.Create("still", "s", GeneratedJson.Default.Answer, _ => Task.FromResult(new Answer("x", 2)));
        PromptTool text = PromptTool.Create("text", "t", (JsonTypeInfo<string>?)null, _ => Task.FromResult("plain"));

        Assert.Equal(PromptJson.Schema(PromptJson.Reflected<Question>()).GetRawText(), tool.InputSchema.GetRawText());
        Assert.Equal("""{"summary":"a","score":1,"details":null}""", await tool.Run(JsonElement.Parse("""{"task":"a","items":[],"level":"Low"}""")));
        Assert.Equal("""{"summary":"x","score":2,"details":null}""", await still.Run(JsonElement.Parse("{}")));
        Assert.Equal("plain", await text.Run(JsonElement.Parse("{}")));
        Assert.Throws<ArgumentException>(() => PromptTool.Create("none", "n", (JsonTypeInfo<Answer>?)null, _ => Task.FromResult(new Answer("x", 2))));
    }
}
