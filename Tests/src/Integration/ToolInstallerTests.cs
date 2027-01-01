namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ToolInstallerTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly HttpListener server;

    private readonly string address;

    public ToolInstallerTests()
    {
        (server, string url) = LocalListener.Start();
        address = $"{url}/";
    }

    public void Dispose()
    {
        server.Close();
        temp.Dispose();
    }

    private async Task Serve(string? script)
    {
        HttpListenerContext context = await server.GetContextAsync();
        context.Response.StatusCode = script is null ? 404 : 200;
        context.Response.Close(Encoding.UTF8.GetBytes(script ?? string.Empty), true);
    }

    private PromptTools Subject()
        => new(() => new PromptEnvironment { CodexCommand = "liveai-not-there" }, new ToolFinder(temp.Path, _ => null), new ToolInstaller(_ => new ToolInstall { Program = "sh", Script = new Uri(address), After = ["--flag"], Variables = new Dictionary<string, string> { ["QUIET"] = "1" } }));

    [Fact]
    public async Task Install_RunsTheScriptAndGivesTheProgram()
    {
        string place = temp.Combine(".local/bin");
        Task serving = Serve($"echo \"installing $1 $QUIET\"\nmkdir -p '{place}'\nprintf '#!/bin/sh\\n' > '{place}/codex'\nchmod +x '{place}/codex'\n");
        List<string> lines = [];
        Mock<IProgress<string>> progress = new();
        progress.Setup(told => told.Report(It.IsAny<string>())).Callback<string>(lines.Add);

        Assert.Equal(Path.Combine(place, "codex"), await Subject().Install(PromptProvider.Codex, progress.Object));

        await serving;
        Assert.Equal(["installing --flag 1"], lines);
    }

    [Theory]
    [InlineData("echo no space >&2; exit 3", PromptFailureKind.Unknown, "no space")]
    [InlineData(null, PromptFailureKind.Connection, "could not be downloaded")]
    public async Task Install_ThatFails_SaysWhy(string? script, PromptFailureKind kind, string reason)
    {
        Task serving = Serve(script);

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => Subject().Install(PromptProvider.Codex));

        await serving;
        Assert.Equal(kind, exception.Failure.Kind);
        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PromptProvider.Claude)]
    [InlineData(PromptProvider.Codex)]
    [InlineData(PromptProvider.Copilot)]
    [InlineData(PromptProvider.Local)]
    public void EveryTool_HasAWayOnEverySystem(PromptProvider provider)
    {
        foreach (bool windows in (bool[])[false, true])
        {
            ToolInstall way = new ToolInstaller(null, windows).Way(provider);
            Assert.True(way.Script is null ? way.Before.Count > 0 : way.Script.Scheme == "https");
        }
    }
}
