namespace Markwardt.LiveAi.Tests.Unit;

public sealed class CopilotConnectionTests
{
    private readonly MemoryStream sent = new();

    [Fact]
    public async Task Request_WritesAFramedMessageAndReadsItsAnswerAfterTheNotificationsBeforeIt()
    {
        using AnonymousPipeServerStream output = new(PipeDirection.Out);
        using AnonymousPipeClientStream reading = new(PipeDirection.In, output.ClientSafePipeHandle);
        CopilotConnection connection = new(sent, reading);

        Task<JsonElement> request = connection.Request("ping", new JsonObject { ["text"] = "é" });
        await Write(output, """{"jsonrpc":"2.0","method":"note","params":{"text":"é"}}""");
        await Write(output, """{"jsonrpc":"2.0","id":1,"result":{"ok":true}}""");

        Assert.True((await request.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("ok").GetBoolean());
        Assert.Equal("é", (await connection.Next())!.Value.GetProperty("params").GetProperty("text").GetString());
        string body = """{"jsonrpc":"2.0","id":1,"method":"ping","params":{"text":"\u00E9"}}""";
        Assert.Equal($"Content-Length: {body.Length}\r\n\r\n{body}", Encoding.UTF8.GetString(sent.ToArray()));
        output.Dispose();
        Assert.Null(await connection.Next());
    }

    [Fact]
    public async Task Request_ThatIsRefusedOrLeftUnansweredFails()
    {
        using AnonymousPipeServerStream output = new(PipeDirection.Out);
        using AnonymousPipeClientStream reading = new(PipeDirection.In, output.ClientSafePipeHandle);
        CopilotConnection connection = new(sent, reading);

        Task<JsonElement> refused = connection.Request("ping", []);
        await Write(output, """{"jsonrpc":"2.0","id":1,"error":{"code":1,"message":"no"}}""");
        Assert.Equal("no", (await Assert.ThrowsAsync<PromptSessionException>(() => refused.WaitAsync(TimeSpan.FromSeconds(10)))).Message);
        Task<JsonElement> unanswered = connection.Request("ping", []);
        output.Dispose();

        await Assert.ThrowsAsync<PromptSessionException>(() => unanswered.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private async Task Write(Stream output, string body)
    {
        await output.WriteAsync(Encoding.UTF8.GetBytes($"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}"));
        await output.FlushAsync();
    }
}
