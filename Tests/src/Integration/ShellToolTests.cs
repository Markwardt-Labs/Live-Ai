namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ShellToolTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly PromptTool shell;

    public ShellToolTests()
        => shell = new ShellTools().Create(temp.Path, new PromptTasks());

    public void Dispose()
        => temp.Dispose();

    private Task<string> Run(string command, CancellationToken cancellation = default)
        => RunJson(JsonSerializer.Serialize(new { command }), cancellation);

    private Task<string> RunJson(string json, CancellationToken cancellation)
        => shell.Run(JsonDocument.Parse(json).RootElement, cancellation);

    [Fact]
    public void Tool_IsNamedShellAndDescribesItsArguments()
    {
        JsonElement properties = shell.InputSchema.GetProperty("properties");

        Assert.Equal("shell", shell.Name);
        Assert.Equal("shell", new PromptLibraryTools().ShellName);
        Assert.True(properties.TryGetProperty("command", out JsonElement _));
        Assert.True(properties.TryGetProperty("working_directory", out JsonElement _));
        Assert.True(properties.TryGetProperty("timeout_seconds", out JsonElement _));
        Assert.Equal(["command"], shell.InputSchema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.DoesNotContain(new PromptLibraryTools().Names, name => name == "shell");
    }

    [Fact]
    public async Task Run_ReturnsTheOutputAndTheExitCode()
        => Assert.Equal("hello\n(exit code 0)", await Run("echo hello"));

    [Fact]
    public async Task Run_IncludesStandardErrorAndAFailingExitCode()
    {
        string result = await Run("echo out; echo err 1>&2; exit 3");

        Assert.Contains("out", result);
        Assert.Contains("err", result);
        Assert.EndsWith("(exit code 3)", result);
    }

    [Fact]
    public async Task Run_WithNoOutput_ReturnsJustTheExitCode()
        => Assert.Equal("(exit code 0)", await Run("true"));

    [Fact]
    public async Task Run_StartsInTheGivenFolderUnlessTheAiNamesAnother()
    {
        Directory.CreateDirectory(temp.Combine("other"));

        Assert.Equal($"{temp.Path}\n(exit code 0)", await Run("pwd"));
        Assert.Equal($"{temp.Combine("other")}\n(exit code 0)", await RunJson(JsonSerializer.Serialize(new { command = "pwd", working_directory = temp.Combine("other") }), default));
    }

    [Fact]
    public async Task Run_GivesTheCommandNoInputToWaitFor()
        => Assert.Equal("(exit code 0)", await Run("cat"));

    [Fact]
    public async Task Run_CanDoAnythingTheUserCan()
    {
        await Run("echo made > made.txt && mkdir sub && cp made.txt sub/copy.txt");

        Assert.Equal("made\n", await File.ReadAllTextAsync(temp.Combine("sub/copy.txt")));
    }

    [Fact]
    public async Task Run_StopsACommandThatRunsPastItsTimeout()
    {
        DateTime begun = DateTime.UtcNow;

        string result = await RunJson(JsonSerializer.Serialize(new { command = "echo before; sleep 20", timeout_seconds = 1 }), default);

        Assert.Contains("before", result);
        Assert.EndsWith("(timed out after 1 seconds and stopped)", result);
        Assert.True(DateTime.UtcNow - begun < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Run_StopsTheCommandWhenTheCallIsCancelled()
    {
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(300));
        DateTime begun = DateTime.UtcNow;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run("sleep 20", cancellation.Token));

        Assert.True(DateTime.UtcNow - begun < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Run_KeepsTheStartAndTheEndOfVeryLongOutput()
    {
        string result = await Run("seq -f 'line %g' 1 30000");

        Assert.StartsWith("line 1\nline 2\n", result);
        Assert.Contains("left out ...]", result);
        Assert.DoesNotContain("line 9000\n", result);
        Assert.EndsWith("line 29999\nline 30000\n(exit code 0)", result);
        Assert.True(result.Length < 70000);
    }

    [Fact]
    public async Task Run_CutsTheMiddleOfAHugeLine()
    {
        string result = await Run("printf start; head -c 300000 /dev/zero | tr '\\0' 'a'; echo end");

        Assert.StartsWith("startaaa", result);
        Assert.Contains("characters left out ...]", result);
        Assert.EndsWith("aaaend\n(exit code 0)", result);
        Assert.True(result.Length < 9000);
    }

    [Fact]
    public async Task Run_KeepsOnlyTheLastStateOfARedrawnLine()
    {
        string result = await Run("printf '10%%\\r50%%\\r'; sleep 0.1; printf '100%%\\r\\nnext\\r\\nlast\\r'");

        Assert.Equal("100%\nnext\nlast\n(exit code 0)", result);
    }

    [Fact]
    public async Task Run_DoesNotWaitForABackgroundProcessThatKeepsTheOutputOpen()
    {
        PromptTool quick = new ShellTools { PipeGrace = TimeSpan.FromMilliseconds(100) }.Create(temp.Path, new PromptTasks());
        DateTime begun = DateTime.UtcNow;

        string result = await Call(quick, new { command = "sleep 3 & echo started" });

        Assert.Equal("started\n(exit code 0)", result);
        Assert.True(DateTime.UtcNow - begun < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Run_InAFolderThatDoesNotExist_ThrowsWithAClearMessage()
    {
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => RunJson(JsonSerializer.Serialize(new { command = "true", working_directory = temp.Combine("missing") }), default));

        Assert.StartsWith("The command could not be started", exception.Message);
    }

    [Fact]
    public async Task Run_ClampsTheTimeoutToAtLeastOneSecond()
    {
        string result = await RunJson(JsonSerializer.Serialize(new { command = "echo quick", timeout_seconds = -5 }), default);

        Assert.Equal("quick\n(exit code 0)", result);
    }

    private Task<string> Call(PromptTool tool, object arguments)
        => tool.Run(JsonSerializer.SerializeToElement(arguments), default);

    [Fact]
    public async Task Run_PutsOutWhatTheCommandWritesWhileItRuns()
    {
        TaskCompletionSource<string> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock<IProgress<string>> output = new();
        output.Setup(mock => mock.Report(It.IsAny<string>())).Callback<string>(text => first.TrySetResult(text));
        string command = $"echo one; while [ ! -e '{temp.Combine("go")}' ]; do sleep 0.02; done; echo two";

        Task<PromptToolResult> running = shell.Handler(new PromptToolCall { Arguments = JsonSerializer.SerializeToElement(new { command }), Output = output.Object }, CancellationToken.None);

        Assert.Equal("one\n", await first.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(running.IsCompleted);
        await File.WriteAllTextAsync(temp.Combine("go"), string.Empty);
        Assert.Equal("one\ntwo\n(exit code 0)", (await running).Text);
        output.Verify(mock => mock.Report("two\n"), Times.Once);
    }
}
