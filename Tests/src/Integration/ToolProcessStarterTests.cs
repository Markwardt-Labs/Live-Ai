namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ToolProcessStarterTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly List<(string Workspace, string Folder, string Command)> started = [];

    private readonly Mock<IToolProcessStarter> starter = new();

    public ToolProcessStarterTests()
        => starter.Setup(x => x.Start(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns((string workspace, string folder, string command) =>
        {
            started.Add((workspace, folder, command));
            ProcessStartInfo start = new("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add($"echo elsewhere; {command}");
            return Process.Start(start)!;
        });

    public void Dispose()
        => temp.Dispose();

    [Fact]
    public async Task TheShellTool_RunsItsCommandsThroughTheStarterOfTheEnvironment()
    {
        PromptTool shell = new PromptLibraryTools(null, null, () => starter.Object).CreateShell(temp.Path, new PromptTasks());

        string result = await shell.Handler(JsonDocument.Parse("""{"command":"echo hello"}""").RootElement, default);

        Assert.Equal("elsewhere\nhello\n(exit code 0)", result);
        Assert.Equal([(temp.Path, temp.Path, "echo hello")], started);
    }

    [Fact]
    public async Task AFolderTheAiNames_IsPassedWithTheWorkspaceFolderSoTheStarterCanKeepItInside()
    {
        PromptTool shell = new PromptLibraryTools(null, null, () => starter.Object).CreateShell(temp.Path, new PromptTasks());

        await shell.Handler(JsonDocument.Parse("""{"command":"true","working_directory":"/"}""").RootElement, default);

        Assert.Equal([(temp.Path, "/", "true")], started);
    }

    [Fact]
    public async Task BackgroundTasks_StartThroughTheStarterToo()
    {
        PromptTasks tasks = new(null, null, () => starter.Object);

        string id = tasks.StartCommand(temp.Path, "echo background", 30);
        await Task.Delay(500);

        Assert.Single(started);
        Assert.Equal("echo background", started[0].Command);
        Assert.False(string.IsNullOrEmpty(id));
    }

    [Fact]
    public async Task WithoutAStarter_CommandsRunHere()
    {
        PromptTool shell = new PromptLibraryTools(null, null, () => null).CreateShell(temp.Path, new PromptTasks());

        string result = await shell.Handler(JsonDocument.Parse("""{"command":"echo hello"}""").RootElement, default);

        Assert.Equal("hello\n(exit code 0)", result);
    }
}
