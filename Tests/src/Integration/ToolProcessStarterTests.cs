namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ToolProcessStarterTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly List<(string Workspace, string Folder, string Command)> started = [];

    private readonly List<string?> temporary = [];

    private readonly Mock<IToolProcessStarter> starter = new();

    public ToolProcessStarterTests()
        => starter.Setup(x => x.Start(It.IsAny<PromptToolCommand>())).Returns((PromptToolCommand command) =>
        {
            started.Add((command.WorkspaceFolder, command.WorkingFolder, command.Command));
            temporary.Add(command.TempFolder);
            ProcessStartInfo start = new("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add($"echo elsewhere; {command.Command}");
            return Process.Start(start)!;
        });

    public void Dispose()
        => temp.Dispose();

    [Fact]
    public async Task TheShellTool_RunsItsCommandsThroughTheStarterOfTheEnvironment()
    {
        PromptTool shell = new ShellTools().Create(temp.Path, new PromptTasks(starter: () => starter.Object));

        string result = await shell.Run(JsonDocument.Parse("""{"command":"echo hello"}""").RootElement, default);

        Assert.Equal("elsewhere\nhello\n(exit code 0)", result);
        Assert.Equal([(temp.Path, temp.Path, "echo hello")], started);
    }

    [Fact]
    public async Task AFolderTheAiNames_IsPassedWithTheWorkspaceFolderSoTheStarterCanKeepItInside()
    {
        PromptTool shell = new ShellTools().Create(temp.Path, new PromptTasks(starter: () => starter.Object));

        await shell.Run(JsonDocument.Parse("""{"command":"true","working_directory":"/"}""").RootElement, default);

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
    public async Task TheStarter_IsGivenTheTemporaryFolderOfTheSession()
    {
        Mock<IPromptTasks> tasks = new();
        tasks.Setup(mock => mock.Hold()).Returns(new CommandHold("/the/temp"));
        tasks.SetupGet(mock => mock.Starter).Returns(starter.Object);
        PromptTool shell = new ShellTools().Create(temp.Path, tasks.Object);

        await shell.Run(JsonDocument.Parse("""{"command":"true"}""").RootElement, default);

        Assert.Equal(["/the/temp"], temporary);
    }

    [Theory]
    [InlineData("/the/temp", "/the/temp")]
    [InlineData(null, "unset")]
    public async Task ACommandHere_FindsTheTemporaryFolderInItsEnvironment(string? folder, string expected)
    {
        ShellProcess shell = new();
        ShellOutput output = new();
        using IShellCommand command = shell.Start(temp.Path, "echo \"${LIVEAI_TEMP-unset}\"", tempFolder: folder);

        await shell.Read(command.Process, output);

        Assert.Equal(expected, output.ToString().Trim());
    }

    [Fact]
    public async Task ACommandHere_HasTheVariablesThatAreSetAndNotThoseThatAreRemoved()
    {
        System.Environment.SetEnvironmentVariable("LIVEAI_TEST_SECRET", "secret");

        try
        {
            PromptTasks tasks = new(variables: new Dictionary<string, string?> { ["LIVEAI_TEST_SECRET"] = null, ["LIVEAI_TEST_GIVEN"] = "given" });
            string command = "echo ${LIVEAI_TEST_SECRET-unset} ${LIVEAI_TEST_GIVEN-unset}";
            PromptTool shell = new ShellTools().Create(temp.Path, tasks);

            string result = await shell.Run(JsonSerializer.SerializeToElement(new { command }), default);
            tasks.StartCommand(temp.Path, $"{command} > background.txt", 30);

            Assert.Equal("unset given\n(exit code 0)", result);
            await PromptAssert.Eventually(() => File.Exists(temp.Combine("background.txt")) && File.ReadAllText(temp.Combine("background.txt")) == "unset given\n");
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("LIVEAI_TEST_SECRET", null);
        }
    }

    [Fact]
    public async Task TheStarter_IsGivenTheVariablesToSetAndToRemove()
    {
        Dictionary<string, string?> variables = new() { ["SECRET"] = null, ["GIVEN"] = "given" };
        PromptTool shell = new ShellTools().Create(temp.Path, new PromptTasks(starter: () => starter.Object, variables: variables));

        await shell.Run(JsonDocument.Parse("""{"command":"true"}""").RootElement, default);

        starter.Verify(x => x.Start(It.Is<PromptToolCommand>(command => command.Variables == variables)));
    }

    [Fact]
    public async Task WithoutAStarter_CommandsRunHere()
    {
        PromptTool shell = new ShellTools().Create(temp.Path, new PromptTasks(starter: () => null));

        string result = await shell.Run(JsonDocument.Parse("""{"command":"echo hello"}""").RootElement, default);

        Assert.Equal("hello\n(exit code 0)", result);
    }
}
