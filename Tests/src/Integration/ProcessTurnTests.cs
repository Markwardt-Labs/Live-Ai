namespace Markwardt.LiveAi.Tests.Integration;

/// <summary>
/// What the process of every provider has to do when input or an interrupt arrives just as its work begins or ends, which a session cannot be made to do at a moment of a test's choosing.
/// </summary>
[Collection("Processes")]
public sealed class ProcessTurnTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly TimeSpan limit = TimeSpan.FromSeconds(20);

    public void Dispose()
        => temp.Dispose();

    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    [InlineData("copilot")]
    [InlineData("local")]
    public async Task InputThatComesAsTheWorkEndsIsRefusedAtOnce(string provider)
    {
        await using ProviderHarness harness = provider switch { "claude" => new ClaudeStandIn(), "codex" => new CodexStandIn(), "copilot" => new CopilotStandIn(), _ => new OpenCodeStandIn() };
        await using IPromptProcess process = await Open(harness.Engine, harness.Temp.Path);
        bool? taken = null;

        await foreach (PromptEngineEvent output in process.Run(Input("mk-say-alpha")))
        {
            if (output.Kind == PromptEngineEventKind.Finished)
            {
                taken = await process.Steer(Input("mk-say-beta")).WaitAsync(limit);
            }
        }

        Assert.False(taken);
        Assert.True(process.IsRunning);
        Assert.DoesNotContain("mk-say-beta", harness.Given(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInterruptOfClaudeThatMeetsTheEndOfItsWorkDoesNotWaitForTheInputItTookBack()
    {
        ClaudeEngine engine = new(temp.Script("claude", """
            while IFS= read -r line; do
              case "$line" in
              *'"subtype":"interrupt"'*) echo '{"type":"result","is_error":false,"session_id":"s"}';;
              *mk-hold-alpha*) echo '{"type":"assistant","session_id":"s","message":{"content":[{"type":"text","text":"working"}]}}';;
              esac
            done
            """), temp.Combine("state"));
        await using IPromptProcess process = await Open(engine, temp.Path);
        List<PromptEngineEventKind> kinds = [];

        await foreach (PromptEngineEvent output in process.Run(Input("mk-hold-alpha"), new CancellationTokenSource(limit).Token))
        {
            kinds.Add(output.Kind);

            if (output.Kind == PromptEngineEventKind.Reply)
            {
                Assert.True(await process.Steer(Input("mk-say-beta")));
                Assert.True(await process.Interrupt());
            }
        }

        Assert.Equal(PromptEngineEventKind.Finished, kinds[^1]);
        // It may still run the input.
        Assert.False(process.IsRunning);
    }

    [Fact]
    public async Task AnInterruptOfClaudeWhileThePromptIsWrittenIsSentAfterIt()
    {
        ClaudeEngine engine = new(temp.Script("claude", """
            while [ ! -f "$PWD/read" ]; do sleep 0.02; done
            while IFS= read -r line; do
              case "$line" in
              *'"subtype":"interrupt"'*) echo '{"type":"result","is_error":true,"subtype":"error_during_execution","session_id":"s"}';;
              *mk-hold-alpha*) echo first > "$PWD/order";;
              esac
            done
            """), temp.Combine("state"));
        await using IPromptProcess process = await Open(engine, temp.Path);
        Task<List<PromptEngineEvent>> running = process.Run(Input($"mk-hold-alpha {new string('x', 512 * 1024)}"), new CancellationTokenSource(limit).Token).ToListAsync().AsTask();

        Assert.True(await process.Interrupt());
        await File.WriteAllTextAsync(temp.Combine("read"), string.Empty);

        Assert.Equal(PromptEngineEventKind.Failed, (await running)[^1].Kind);
        Assert.True(File.Exists(temp.Combine("order")));
        Assert.True(process.IsRunning);
    }

    private PromptInput Input(string text)
        => new() { Id = Guid.NewGuid().ToString(), Text = text, Model = string.Empty };

    private async Task<IPromptProcess> Open(IPromptEngine engine, string folder)
    {
        PromptEngineStart given = new() { WorkingFolder = folder, Instructions = string.Empty, Model = string.Empty };
        await engine.Prepare(given);
        return new TurnRunner().Open(engine, engine.CreatePersistentStart(given), given);
    }
}
