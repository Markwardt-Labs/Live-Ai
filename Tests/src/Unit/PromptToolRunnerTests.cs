namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptToolRunnerTests
{
    private readonly PromptToolRunner runner = new();

    private PromptTool Tool(Func<PromptToolCall, CancellationToken, Task<PromptToolResult>> handler, SynchronizationContext? context = null)
        => new() { Name = "mine", Description = "d", InputSchema = JsonElement.Parse("""{"type":"object"}"""), Handler = handler, Context = context };

    private Task<PromptToolResult> Give(bool showsImages, string text, params PromptAttachment[] files)
        => runner.Run(Tool((_, _) => Task.FromResult(new PromptToolResult { Text = text, Files = files })), new PromptToolCall { Arguments = default }, showsImages);

    private PromptAttachment File(string name, string type, byte[] content)
        => new() { Name = name, MediaType = type, Content = content };

    [Fact]
    public async Task AnImage_IsTypedByItsContent()
    {
        PromptToolResult result = await Give(true, "look", File("a.png", "image/png", FakeImageGenerator.Jpeg));

        Assert.Equal("look", result.Text);
        Assert.Equal("image/jpeg", Assert.Single(result.Files).MediaType);
    }

    [Fact]
    public async Task AnImageTheModelCannotBeShown_IsLeftOutAndNamed()
    {
        PromptToolResult result = await Give(false, "look", File("a.png", "image/png", FakeImageGenerator.Png));

        Assert.Empty(result.Files);
        Assert.Contains("'a.png' was left out", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATextFile_BecomesPartOfTheText()
    {
        PromptToolResult result = await Give(true, "look", File("a.md", "text/markdown", [.. "# Title"u8]));

        Assert.Empty(result.Files);
        Assert.StartsWith("look", result.Text, StringComparison.Ordinal);
        Assert.Contains("a.md", result.Text, StringComparison.Ordinal);
        Assert.Contains("# Title", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnythingElse_IsRefused()
    {
        InvalidOperationException other = await Assert.ThrowsAsync<InvalidOperationException>(() => Give(true, string.Empty, File("a.pdf", "application/pdf", [1])));
        InvalidOperationException large = await Assert.ThrowsAsync<InvalidOperationException>(() => Give(true, string.Empty, File("b.png", "image/png", [.. FakeImageGenerator.Png, .. new byte[5 * 1024 * 1024]])));

        Assert.Contains("a.pdf", other.Message, StringComparison.Ordinal);
        Assert.Contains("larger than 5 MB", large.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AToolWithAContext_RunsThereAndGoesOnThere()
    {
        Pump pump = new();
        List<SynchronizationContext?> seen = [];
        Task<PromptToolResult> running = runner.Run(Tool(async (_, _) =>
        {
            seen.Add(SynchronizationContext.Current);
            await Task.Yield();
            seen.Add(SynchronizationContext.Current);
            return "done";
        }, pump), new PromptToolCall { Arguments = default }, true);

        Assert.False(running.IsCompleted);
        pump.Turn();
        pump.Turn();

        Assert.Equal("done", (await running.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        Assert.Equal([pump, pump], seen);
    }

    [Fact]
    public async Task ACallCancelledBeforeItsTurn_IsNotRun()
    {
        Pump pump = new();
        bool ran = false;
        using CancellationTokenSource cancellation = new();
        Task<PromptToolResult> running = runner.Run(Tool((_, _) =>
        {
            ran = true;
            return Task.FromResult<PromptToolResult>("done");
        }, pump), new PromptToolCall { Arguments = default }, true, cancellation.Token);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(10)));
        pump.Turn();

        Assert.False(ran);
    }

    [Fact]
    public async Task AHandlerThatThrowsInItsContext_FailsTheCallAndNotTheContext()
    {
        Pump pump = new();
        Task<PromptToolResult> running = runner.Run(Tool((_, _) => throw new InvalidOperationException("broke"), pump), new PromptToolCall { Arguments = default }, true);

        pump.Turn();

        Assert.Equal("broke", (await Assert.ThrowsAsync<InvalidOperationException>(() => running)).Message);
    }

    /// <summary>
    /// Runs what was posted when it is told to, as the main thread of a game does.
    /// </summary>
    private sealed class Pump : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> posted = [];

        public override void Post(SendOrPostCallback d, object? state)
            => posted.Add((d, state));

        public void Turn()
        {
            Assert.True(posted.TryTake(out (SendOrPostCallback Work, object? State) next, TimeSpan.FromSeconds(10)));
            SynchronizationContext? before = Current;
            SetSynchronizationContext(this);

            try
            {
                next.Work(next.State);
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }
    }
}
