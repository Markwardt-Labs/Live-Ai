namespace Markwardt.LiveAi.Tests.Integration;

/// <summary>
/// Prompts on a local server that takes one at a time, whose tools wait for other work on it. The tools are called on the server the session offers them on, as the AI would.
/// </summary>
[Collection("Processes")]
public sealed class LocalPlacesTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly Dictionary<string, ClaudeStandIn> ais = [];

    private readonly RecordingToolHost host = new();

    private readonly HttpClient client = new();

    private readonly List<IPromptSession> open = [];

    private readonly IPrompter prompter;

    public LocalPlacesTests()
        => prompter = TestServices.MakePrompter(setup => ais[((LocalSetup)setup).Server!.AbsolutePath].Engine, temp.Combine("data"), host);

    public static TheoryData<string> Endings => ["interrupt", "stop", "dispose", "cancel"];

    private TimeSpan Limit { get; } = TimeSpan.FromSeconds(30);

    public Task InitializeAsync()
        => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (IPromptSession session in open)
        {
            await session.DisposeAsync().AsTask().WaitAsync(Limit);
        }

        foreach (ClaudeStandIn ai in ais.Values)
        {
            await ai.DisposeAsync();
        }

        client.Dispose();
        temp.Dispose();
    }

    [Fact]
    public async Task Delegate_RunsItsHelperOnThePlaceOfThePromptWhichHasItBack()
    {
        (IPromptSession session, ClaudeStandIn ai, IPromptWork work, IPromptToolServer tools) = await Working("mk-work-alpha");

        Assert.Contains("re:mk-say-beta", await Call(tools, "delegate", """{"task":"mk-say-beta"}"""));
        IPromptWork other = (await Create()).Session.Start("mk-say-gamma");
        await Waits(other);
        Assert.False(other.Result.IsCompleted);
        ai.Release();

        Assert.Equal("re:mk-work-alpha", (await work.Result.WaitAsync(Limit)).Text);
        Assert.Equal("re:mk-say-gamma", (await other.Result.WaitAsync(Limit)).Text);
    }

    [Fact]
    public async Task Delegate_WhileAsManyHelpersAsThereCanBeWaitForThePlace_LetsThemAllRun()
    {
        (_, ClaudeStandIn ai, IPromptWork work, IPromptToolServer tools) = await Working("mk-work-alpha");

        foreach (string task in (string[])["mk-say-beta", "mk-say-gamma", "mk-say-delta"])
        {
            Assert.Contains("Started task-", await Call(tools, "delegate", $$"""{"task":"{{task}}","background":true}"""));
        }

        string answer = await Call(tools, "delegate", """{"task":"mk-say-epsilon"}""");
        string reported = string.Empty;

        while (!reported.Contains("task-1 finished") || !reported.Contains("task-2 finished") || !reported.Contains("task-3 finished"))
        {
            reported += await Call(tools, "task_wait", """{"timeout_seconds":20}""");
        }

        ai.Release();
        Assert.Contains("re:mk-say-epsilon", answer);
        Assert.Equal(PromptEnd.Answered, (await work.Result.WaitAsync(Limit)).End);
    }

    [Fact]
    public async Task ABackgroundHelper_WaitsForThePlaceUntilTheAiWaitsForIt()
    {
        (_, ClaudeStandIn ai, IPromptWork work, IPromptToolServer tools) = await Working("mk-work-alpha");

        await Call(tools, "delegate", """{"task":"mk-say-beta","background":true}""");
        await Task.Delay(500);
        Assert.Contains("task-1 is still running", await Call(tools, "task_wait", """{"timeout_seconds":0}"""));
        Assert.Contains("re:mk-say-beta", await Call(tools, "task_wait", """{"timeout_seconds":20}"""));

        ai.Release();
        Assert.Equal(PromptEnd.Answered, (await work.Result.WaitAsync(Limit)).End);
    }

    [Theory]
    [InlineData("request")]
    [InlineData("result")]
    [InlineData("events")]
    [InlineData("fork")]
    [InlineData("send")]
    public async Task ATool_CanAskOtherWorkOfTheSameServer(string way)
    {
        (IPromptSession other, _) = await Create();
        IPromptSession? asking = null;
        PromptTool tool = Tool(async _ =>
        {
            switch (way)
            {
                case "request":
                    return await other.Request("mk-say-beta");
                case "result":
                    return (await other.Start("mk-say-beta").Result).Text;
                case "events":
                    List<PromptEvent> events = await other.Start("mk-say-beta").Events().ToListAsync();
                    return events.OfType<PromptMessageEvent>().Single().Text;
                case "fork":
                    await using (IPromptSession fork = await asking!.Fork(new PromptForkOptions { SkipRunning = true }))
                    {
                        return await fork.Request("mk-say-beta");
                    }
                default:
                    await other.Send("mk-say-beta");
                    return (await other.Start("mk-say-gamma", new PromptRequestOptions { Mode = PromptRequestMode.Queued }).Result).Text;
            }
        });
        (asking, ClaudeStandIn ai, IPromptWork work, IPromptToolServer tools) = await Working("mk-work-alpha", tool);

        Assert.Contains(way == "send" ? "re:mk-say-gamma" : "re:mk-say-beta", await Call(tools, "ask_other", "{}"));
        ai.Release();

        Assert.Equal(PromptEnd.Answered, (await work.Result.WaitAsync(Limit)).End);
    }

    [Fact]
    public async Task AToolThatHasWaited_HasThePlaceBackAheadOfPromptsThatWaitedLonger()
    {
        TaskCompletionSource<string> given = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (_, ClaudeStandIn ai, IPromptWork work, IPromptToolServer tools) = await Working("mk-work-alpha", Tool(cancellation => Lent(given.Task, cancellation)));
        (IPromptSession second, ClaudeStandIn secondAi) = await Create();
        (IPromptSession third, _) = await Create();

        Task<string> call = Call(tools, "ask_other", "{}");
        IPromptWork running = second.Start("mk-work-beta");
        await Until(() => secondAi.IsBusy);
        IPromptWork waiting = third.Start("mk-say-gamma");
        await Waits(waiting);
        given.SetResult("given");
        await Waits(work);
        Assert.False(call.IsCompleted);
        secondAi.Release();

        Assert.Contains("given", await call.WaitAsync(Limit));
        Assert.Equal(PromptEnd.Answered, (await running.Result.WaitAsync(Limit)).End);
        await Task.Delay(300);
        Assert.False(waiting.Result.IsCompleted);
        ai.Release();
        Assert.Equal(PromptEnd.Answered, (await work.Result.WaitAsync(Limit)).End);
        Assert.Equal("re:mk-say-gamma", (await waiting.Result.WaitAsync(Limit)).Text);
    }

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task EndingWorkWhoseHelperWaitsForThePlace_KeepsNobodyWaiting(string ending)
    {
        (IPromptSession session, _, IPromptWork work, IPromptToolServer tools) = await Working("mk-hold-alpha");
        (IPromptSession second, ClaudeStandIn secondAi) = await Create();
        IPromptWork running = second.Start("mk-work-beta");
        await Waits(running);
        Task<string> call = Call(tools, "delegate", """{"task":"mk-say-gamma"}""");
        await Until(() => secondAi.IsBusy);
        await Task.Delay(300);
        Assert.False(call.IsCompleted);

        await End(session, work, ending);

        await EndsAlone(work, call, running, secondAi);
    }

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task EndingWorkWhoseToolWaitsToHaveThePlaceBack_KeepsNobodyWaiting(string ending)
    {
        TaskCompletionSource<string> given = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (IPromptSession session, _, IPromptWork work, IPromptToolServer tools) = await Working("mk-hold-alpha", Tool(cancellation => Lent(given.Task, cancellation)));
        (IPromptSession second, ClaudeStandIn secondAi) = await Create();
        Task<string> call = Call(tools, "ask_other", "{}");
        IPromptWork running = second.Start("mk-work-beta");
        await Until(() => secondAi.IsBusy);
        given.SetResult("given");
        await Waits(work);

        await End(session, work, ending);

        await EndsAlone(work, call, running, secondAi);
    }

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task EndingWorkThatWaitsForThePlace_LeavesItToTheNext(string ending)
    {
        (_, ClaudeStandIn ai, IPromptWork running, _) = await Working("mk-work-alpha");
        (IPromptSession second, _) = await Create();
        IPromptWork waiting = second.Start("mk-say-beta");
        await Waits(waiting);

        await End(second, waiting, ending);

        await EndsAlone(waiting, Task.CompletedTask, running, ai);
    }

    // The work has ended although the other still runs, which goes on, and the place is free once that is over.
    private async Task EndsAlone(IPromptWork ended, Task call, IPromptWork running, ClaudeStandIn ai)
    {
        Assert.NotEqual(PromptEnd.Answered, (await ended.Result.WaitAsync(Limit)).End);
        await call.ContinueWith(static _ => { }, TaskScheduler.Default).WaitAsync(Limit);
        Assert.False(running.Result.IsCompleted);
        IPromptWork next = (await Create()).Session.Start("mk-say-delta");
        await Waits(next);
        ai.Release();

        Assert.Equal(PromptEnd.Answered, (await running.Result.WaitAsync(Limit)).End);
        Assert.Equal("re:mk-say-delta", (await next.Result.WaitAsync(Limit)).Text);
    }

    private async Task End(IPromptSession session, IPromptWork work, string ending)
    {
        switch (ending)
        {
            case "interrupt":
                Assert.True(await session.Interrupt().WaitAsync(Limit));
                break;
            case "stop":
                await session.Stop().WaitAsync(Limit);
                break;
            case "dispose":
                await session.DisposeAsync().AsTask().WaitAsync(Limit);
                break;
            default:
                work.Cancel();
                break;
        }
    }

    // What a tool does that waits for other work, for as long as the test wants.
    private async Task<string> Lent(Task<string> given, CancellationToken cancellation = default)
    {
        ToolCallScope.Waits();
        return await given.WaitAsync(cancellation);
    }

    private PromptTool Tool(Func<CancellationToken, Task<string>> run)
        => new() { Name = "ask_other", Description = "Asks.", InputSchema = JsonDocument.Parse("""{"type":"object"}""").RootElement, Handler = async (_, cancellation) => await run(cancellation) };

    private async Task<(IPromptSession Session, ClaudeStandIn Ai)> Create(params PromptTool[] tools)
    {
        ClaudeStandIn ai = new();

        // Another path on the same server, as the sessions of one address share a tool.
        Uri server = new($"http://127.0.0.1:9/{ais.Count}");
        ais[server.AbsolutePath] = ai;
        IPromptSession session = await prompter.Create(new LocalSetup { WorkspacePath = temp.Path, Server = server, Model = "model" });
        open.Add(session);

        foreach (PromptTool tool in tools)
        {
            session.Transient.Tools.Add(tool);
        }

        return (session, ai);
    }

    private async Task<(IPromptSession Session, ClaudeStandIn Ai, IPromptWork Work, IPromptToolServer Tools)> Working(string input, params PromptTool[] tools)
    {
        (IPromptSession session, ClaudeStandIn ai) = await Create(tools);
        IPromptWork work = session.Start(input);
        await Until(() => ai.IsBusy);
        return (session, ai, work, host.Servers[^1]);
    }

    private async Task Waits(IPromptWork work)
    {
        await foreach (PromptEvent happened in work.Events().WithCancellation(new CancellationTokenSource(Limit).Token))
        {
            if (happened is PromptWaitingEvent)
            {
                return;
            }
        }

        Assert.Fail("The work did not wait.");
    }

    private async Task Until(Func<bool> condition)
    {
        using CancellationTokenSource limit = new(Limit);

        while (!condition())
        {
            await Task.Delay(20, limit.Token);
        }
    }

    private async Task<string> Call(IPromptToolServer server, string name, string arguments)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, server.Endpoint.Url) { Content = new StringContent($$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{name}}}","arguments":{{{arguments}}}}}""", Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {server.Endpoint.Token}");
        using HttpResponseMessage response = await client.SendAsync(request);
        return await response.Content.ReadAsStringAsync();
    }
}
