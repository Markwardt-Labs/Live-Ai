namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptToolCallsTests
{
    private readonly List<PromptToolOutputEvent> output = [];

    private readonly PromptToolCalls calls;

    public PromptToolCallsTests()
        => calls = new(new ManualTime(), output.Add);

    private PromptToolCallEvent Made(string id, string input = "{}", string server = "liveai")
        => new() { Id = id, Server = server, Name = "mine", Input = JsonElement.Parse(input) };

    private ILiveOutput Begin(string? id, string arguments = "{}")
        => calls.Begin(id, "mine", JsonElement.Parse(arguments));

    [Theory]
    [InlineData("call-1")]
    [InlineData(null)]
    public void OutputBeforeItsCallIsReported_WaitsForIt(string? id)
    {
        using ILiveOutput live = Begin(id);
        live.Report("a");
        Assert.Empty(output);

        calls.Report(Made("call-1"));

        Assert.Equal([new PromptToolOutputEvent { CallId = "call-1", Text = "a" }], output);
    }

    [Theory]
    [InlineData("call-1")]
    [InlineData(null)]
    public void OutputAfterItsCallWasReported_IsPassedOnAtOnce(string? id)
    {
        calls.Report(Made("call-1"));

        using ILiveOutput live = Begin(id);
        live.Report("a");

        Assert.Equal("call-1", Assert.Single(output).CallId);
    }

    [Fact]
    public void CallsWithoutIdentifiers_AreToldApartByTheirArguments()
    {
        using ILiveOutput second = Begin(null, """{"n":2}""");
        using ILiveOutput first = Begin(null, """{"n":1}""");

        calls.Report(Made("call-1", """{ "n": 1 }"""));
        calls.Report(Made("call-2", """{ "n": 2 }"""));
        second.Report("two");
        first.Report("one");

        Assert.Equal([("call-2", "two"), ("call-1", "one")], output.Select(piece => (piece.CallId, piece.Text)));
    }

    [Fact]
    public void ACallThatIsOverOrOfAnotherServer_IsNotTakenForANewOne()
    {
        calls.Report(Made("call-1"));
        calls.Report(new PromptToolResultEvent { Id = "call-1", Output = string.Empty });
        calls.Report(Made("call-2", server: "other"));
        calls.Report(Made("call-3"));

        using ILiveOutput live = Begin(null);
        live.Report("a");

        Assert.Equal("call-3", Assert.Single(output).CallId);
    }

    [Fact]
    public void ATask_IsNamedByItsOwnIdentifier()
    {
        using ILiveOutput live = calls.BeginTask("task-1");

        live.Report("a");

        Assert.Equal([new PromptToolOutputEvent { TaskId = "task-1", Text = "a" }], output);
    }
}
