namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class LocalServerStartTests : IAsyncDisposable
{
    private readonly TempFolder temp = new();

    private readonly string url;

    private HttpListener? listener;

    private Prompter? prompter;

    public LocalServerStartTests()
    {
        (HttpListener found, url) = LocalListener.Start();
        found.Close();
    }

    private LocalSetup Setup => new() { Server = new Uri($"{url}/v1") };

    private string Started => temp.Combine("started.txt");

    public async ValueTask DisposeAsync()
    {
        if (prompter is not null)
        {
            await prompter.DisposeAsync();
        }

        listener?.Close();
        temp.Dispose();
    }

    // The process is what the library sees to, and the test answers for it once it runs.
    private Prompter Make(string command = "sleep 600")
        => prompter = new(temp.Combine("data"), environment: new PromptEnvironment
        {
            LocalCommand = temp.Script("opencode", "exit 0"),
            LocalServerCommands = new Dictionary<Uri, string> { [new Uri($"{url}/v1/")] = $"echo \"$GIVEN $$\" >> '{Started}'; {command}" },
            ToolVariables = new Dictionary<string, string?> { ["GIVEN"] = "given" }
        });

    private async Task Serve(TimeSpan after = default)
    {
        await PromptAssert.Eventually(() => File.Exists(Started));
        await Task.Delay(after);
        listener = new();
        listener.Prefixes.Add($"{url}/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    HttpListenerContext context = await listener.GetContextAsync();
                    context.Response.StatusCode = context.Request.Url!.AbsolutePath == "/v1/models" ? 200 : 404;
                    await context.Response.OutputStream.WriteAsync("""{"data":[{"id":"m"}]}"""u8.ToArray());
                    context.Response.Close();
                }
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
            }
        });
    }

    private bool IsRunning(int process)
        => Directory.Exists($"/proc/{process}");

    [Fact]
    public async Task AServerThatDoesNotAnswer_IsStartedOnceWaitedForAndEndedWithThePrompter()
    {
        Prompter made = Make();
        Task serving = Serve();

        PromptModelList[] lists = await Task.WhenAll(made.ListModels(Setup), made.ListModels(Setup)).WaitAsync(TimeSpan.FromSeconds(30));
        await serving;

        Assert.All(lists, list => Assert.Equal("m", Assert.Single(list.Models).Name));
        string[] started = Assert.Single(await File.ReadAllLinesAsync(Started)).Split(' ');
        Assert.Equal("given", started[0]);
        Assert.True(IsRunning(int.Parse(started[1], CultureInfo.InvariantCulture)));

        await made.DisposeAsync();
        await PromptAssert.Eventually(() => !IsRunning(int.Parse(started[1], CultureInfo.InvariantCulture)));
        await PromptAssert.Fails(PromptFailureKind.Connection, () => new LocalServer($"{url}/nothing").List());
    }

    [Fact]
    public async Task AServerThatAnswers_IsNotStarted()
    {
        await File.WriteAllTextAsync(Started, string.Empty);
        await Serve();

        Assert.Single((await Make().ListModels(Setup)).Models);

        Assert.Empty(await File.ReadAllTextAsync(Started));
    }

    [Fact]
    public async Task ACommandThatFails_SaysWhy()
    {
        PromptException exception = await PromptAssert.Fails(PromptFailureKind.Connection, () => Make("echo 'no such model server' >&2; exit 1").ListModels(Setup));

        Assert.Contains("no such model server", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACommandThatEndsBeforeItsServerAnswers_IsStillWaitedFor()
    {
        Prompter made = Make("exit 0");
        // Answers only once the command is long over.
        Task serving = Serve(TimeSpan.FromSeconds(1));

        Assert.Single((await made.ListModels(Setup).WaitAsync(TimeSpan.FromSeconds(30))).Models);
        await serving;
    }

    [Fact]
    public async Task WhatACommandLeftRunning_EndsWithThePrompter()
    {
        string left = temp.Combine("left.txt");
        Prompter made = Make($"sleep 600 >/dev/null 2>&1 & echo $! > '{left}'");
        Task serving = Serve(TimeSpan.FromSeconds(1));
        await made.ListModels(Setup).WaitAsync(TimeSpan.FromSeconds(30));
        await serving;
        int process = int.Parse(await File.ReadAllTextAsync(left), CultureInfo.InvariantCulture);
        Assert.True(IsRunning(process));

        await made.DisposeAsync();

        await PromptAssert.Eventually(() => !IsRunning(process) || File.ReadAllText($"/proc/{process}/stat").Contains(") Z ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALimitShorterThanTheWaitForAnEndedCommand_StillSaysWhatItWrote()
    {
        prompter = new(temp.Combine("data"), environment: new PromptEnvironment
        {
            LocalCommand = temp.Script("opencode", "exit 0"),
            LocalServerCommands = new Dictionary<Uri, string> { [new Uri($"{url}/v1")] = "echo 'no such model server' >&2; exit 1" },
            LocalServerStartLimit = TimeSpan.FromSeconds(2)
        });

        PromptException exception = await PromptAssert.Fails(PromptFailureKind.Connection, () => prompter.ListModels(Setup));

        Assert.Contains("no such model server", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAddressWithoutACommand_StartsNothing()
    {
        await PromptAssert.Fails(PromptFailureKind.Connection, () => Make().ListModels(new LocalSetup { Server = new Uri($"{url}/v2") }));

        Assert.False(File.Exists(Started));
    }

    [Fact]
    public async Task ASessionsEngine_StartsTheServerToo()
    {
        Prompter made = Make();
        Task serving = Serve();

        PromptModelResolution found = await made.Resolve(Setup with { Model = "m" }).WaitAsync(TimeSpan.FromSeconds(60));
        await serving;

        Assert.EndsWith("/m", found.ModelId, StringComparison.Ordinal);
    }
}
