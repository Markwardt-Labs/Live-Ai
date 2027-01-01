namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptToolTests
{
    private JsonElement Arguments(string json)
        => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Create_DescribesTheToolAndItsInputSchema()
    {
        PromptTool tool = PromptTool.Create<Details, string>("note", "Notes something.", (input, _) => Task.FromResult(input.Note));

        Assert.Equal("note", tool.Name);
        Assert.Equal("Notes something.", tool.Description);
        Assert.Equal("object", tool.InputSchema.GetProperty("type").GetString());
        Assert.True(tool.InputSchema.GetProperty("properties").TryGetProperty("note", out JsonElement _));
    }

    [Fact]
    public async Task Handler_ReadsTheArgumentsIntoTheInputAndReturnsAStringAsItIs()
    {
        PromptTool tool = PromptTool.Create<Details, string>("note", "n", (input, _) => Task.FromResult($"got {input.Note}"));

        Assert.Equal("got hello", await tool.Run(Arguments("""{"note":"hello"}"""), CancellationToken.None));
    }

    [Fact]
    public async Task Handler_WritesOtherOutputsAsJson()
    {
        PromptTool tool = PromptTool.Create<Details, Answer>("rate", "n", (input, _) => Task.FromResult(new Answer(input.Note, 3)));

        Assert.Equal("""{"summary":"x","score":3,"details":null}""", await tool.Run(Arguments("""{"note":"x"}"""), CancellationToken.None));
    }

    [Fact]
    public async Task Handler_PassesTheCancellationToken()
    {
        using CancellationTokenSource cancellation = new();
        CancellationToken seen = default;
        PromptTool tool = PromptTool.Create<Details, string>("note", "n", (input, token) =>
        {
            seen = token;
            return Task.FromResult("ok");
        });

        await tool.Run(Arguments("""{"note":"x"}"""), cancellation.Token);

        Assert.Equal(cancellation.Token, seen);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"note":5}""")]
    [InlineData("null")]
    public async Task Handler_WhenTheArgumentsAreNotTheInput_Throws(string json)
        => await Assert.ThrowsAsync<JsonException>(() => PromptTool.Create<Details, string>("note", "n", (input, _) => Task.FromResult(input.Note)).Run(Arguments(json), CancellationToken.None));

    [Fact]
    public void Create_WithAnInputTypeThatIsNotAnObject_Throws()
        => Assert.Throws<ArgumentException>(() => PromptTool.Create<string, string>("note", "n", (input, _) => Task.FromResult(input)));

    [Fact]
    public async Task Create_WithoutInput_TakesAnObjectWithNothingInIt()
    {
        PromptTool tool = PromptTool.Create("count", "Counts.", _ => Task.FromResult(new Answer("x", 3)));

        Assert.Equal("""{"type":"object","properties":{}}""", tool.InputSchema.GetRawText());
        Assert.Equal("""{"summary":"x","score":3,"details":null}""", await tool.Run(Arguments("{}")));
    }

    [Fact]
    public async Task Create_WithTheCall_LetsTheHandlerPutOutText()
    {
        List<string> written = [];
        PromptToolCall call = new() { Arguments = Arguments("""{"note":"x"}"""), Output = Mock.Of<IProgress<string>>() };
        Mock.Get(call.Output).Setup(mock => mock.Report(It.IsAny<string>())).Callback<string>(written.Add);
        PromptTool typed = PromptTool.Create<Details, string>("a", "a", (input, given, _) =>
        {
            given.Output.Report(input.Note);
            return Task.FromResult("ok");
        });
        PromptTool still = PromptTool.Create<string>("b", "b", (given, _) =>
        {
            given.Output.Report("y");
            return Task.FromResult("ok");
        });

        await typed.Handler(call, CancellationToken.None);
        await still.Handler(call, CancellationToken.None);

        Assert.Equal(["x", "y"], written);
    }

    [Fact]
    public async Task Create_WithAResult_PassesItOnAsItIs()
    {
        PromptToolResult result = new() { Text = "t", Files = [new PromptAttachment { Name = "a.png", MediaType = "image/png", Content = FakeImageGenerator.Png }], IsError = true };

        Assert.Same(result, await PromptTool.Create("give", "g", _ => Task.FromResult(result)).Handler(new PromptToolCall { Arguments = default }, CancellationToken.None));
    }
}
