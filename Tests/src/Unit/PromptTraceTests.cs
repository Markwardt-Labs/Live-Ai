namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptTraceTests
{
    private readonly List<(string Direction, string Type, int Size)> written = [];

    private PromptTrace Trace()
        => new((direction, type, size) => written.Add((direction, type, size)));

    [Theory]
    [InlineData("""{"type":"user","message":{"content":"x"}}""", "user")]
    [InlineData("""{"type":"system","subtype":"init"}""", "system/init")]
    [InlineData("""{"type":"stream_event","event":{"type":"message_start"}}""", "stream_event/message_start")]
    [InlineData("""{"type":"control_request","request":{"subtype":"interrupt"}}""", "control_request/interrupt")]
    [InlineData("""{"id":1,"method":"turn/start","params":{}}""", "turn/start")]
    [InlineData("""{"id":1,"result":{}}""", "response")]
    [InlineData("""{"id":1,"error":{}}""", "error")]
    [InlineData("""{"id":1,"method":"POST","path":"/api/session/ses_0a1b/prompt","body":{}}""", "POST /api/session/{id}/prompt")]
    [InlineData("""{"id":1,"status":200,"body":"x"}""", "response 200")]
    [InlineData("""{"event":{"type":"session.text.delta"}}""", "session.text.delta")]
    [InlineData("""{"type":"text with a secret in it"}""", "unknown")]
    [InlineData("not json", "unknown")]
    [InlineData("[1]", "unknown")]
    public void ReportsTheTypeOfAMessage(string message, string type)
    {
        Trace().Sent(message);

        Assert.Equal(("sent", type, message.Length), Assert.Single(written));
    }

    [Fact]
    public void CountsTheSizeInBytes()
    {
        Trace().Received("é");

        Assert.Equal(("received", "unknown", 2), Assert.Single(written));
    }
}
