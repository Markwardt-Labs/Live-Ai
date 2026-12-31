namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ToolEndpointExtensionsTests
{
    private PromptSessionRecord Record(Action<PromptSessionRecordBuilder>? change = null)
    {
        PromptSessionRecordBuilder builder = new();
        change?.Invoke(builder);
        return builder.Build(new ClaudeEngine());
    }

    private ToolEndpoint Endpoint(bool hasShell = false)
        => new() { Url = "http://127.0.0.1:1/mcp", Token = "t", Names = ["x"], HasShell = hasShell, SessionName = ".liveai-session", TempName = ".liveai-temp" };

    private ToolEndpoint Full(bool hasShell = true)
        => Endpoint(hasShell) with { DownloadName = "download_url", FileLimit = 256L * 1024 * 1024, Retention = TimeSpan.FromMinutes(30) };

    [Fact]
    public void Guidance_TellsTheAiTheThreePlacesAndWhatEachIsFor()
    {
        string text = Full().Guidance(Record());

        Assert.Contains("which is kept for the long term", text);
        Assert.Contains(".liveai-session, fast storage that lasts as long as this session, with files of up to 256 MiB each", text);
        Assert.Contains(".liveai-temp, a temporary folder of this session outside the workspace, where what was not used for 30 minutes is removed", text);
        Assert.Contains("copy it into the workspace with copy_file", text);
        Assert.Contains("Save files from the web with download_url, which puts them in .liveai-temp/downloads", text);
    }

    [Fact]
    public void Guidance_WithAShell_TellsTheAiHowCommandsAndFileToolsNameTheTemporaryFolder()
    {
        string text = Full().Guidance(Record());

        Assert.Contains("The commands you run do not reach .liveai-session", text);
        Assert.Contains("write $LIVEAI_TEMP (%LIVEAI_TEMP% on Windows) in commands", text);
        Assert.Contains(".liveai-temp/ in the file tools", text);
        Assert.Contains("Never write .liveai-temp in a command.", text);
    }

    [Fact]
    public void Guidance_WithoutAShell_SaysNothingAboutCommands()
    {
        string text = Full(false).Guidance(Record());

        Assert.DoesNotContain("commands", text);
        Assert.DoesNotContain("LIVEAI_TEMP", text);
        Assert.Contains(".liveai-temp", text);
    }

    [Fact]
    public void Guidance_WithoutTheDownloadTool_DoesNotMentionIt()
        => Assert.DoesNotContain("download_url", (Full() with { DownloadName = string.Empty }).Guidance(Record()));

    [Fact]
    public void Equals_ComparesWhatTheAiIsToldAboutStorage()
    {
        Assert.NotEqual(Full(), Full() with { FileLimit = 1 });
        Assert.NotEqual(Full(), Full() with { Retention = TimeSpan.FromMinutes(5) });
        Assert.NotEqual(Full(), Full() with { TempName = string.Empty });
        Assert.Equal(Full(), Full());
    }

    [Fact]
    public void Guidance_ForFileToolsWithoutAShell_TellsTheAiItsPathsAreRelativeToItsWorkspaceExceptTheSessionStorage()
    {
        string guidance = Endpoint().Guidance(Record());

        Assert.Contains("file tools", guidance);
        Assert.Contains("relative to your workspace", guidance);
        Assert.Contains(".liveai-session", guidance);
        Assert.DoesNotContain("is empty", guidance);
    }

    [Fact]
    public void Guidance_WhenTheToolMaySearchTheWeb_SaysSoOtherwiseNot()
    {
        Assert.Contains("search the web with your own web search tool", Endpoint().Guidance(Record() with { NativeSearch = true }));
        Assert.Contains("search the web with your own web search tool", ((ToolEndpoint?)null).Guidance(Record() with { NativeSearch = true }));
        Assert.DoesNotContain("search the web", Endpoint().Guidance(Record()));
    }

    [Fact]
    public void Guidance_WithoutToolsSaysThereAreNone()
        => Assert.Contains("You have no tools", ((ToolEndpoint?)null).Guidance(Record()));

    [Fact]
    public void Guidance_WithTheShellAndFileToolsMentionsBothAndTheSessionStorage()
    {
        string text = Endpoint(true).Guidance(Record());

        Assert.Contains("a shell tool and file tools", text);
        Assert.Contains("unless it starts with .liveai-session", text);
        Assert.Contains("The shell tool starts in your workspace.", text);
        Assert.DoesNotContain("no shell", text);
    }

    [Fact]
    public void Equals_ComparesTheShellFlagToo()
        => Assert.NotEqual(Endpoint(false), Endpoint(true));

    [Fact]
    public void Guidance_WithFileTools_PointsAtThemAndAtTheWorkspaceAndTheSessionStorage()
    {
        string text = Endpoint().Guidance(Record());

        Assert.Contains("no shell", text);
        Assert.Contains("relative to your workspace", text);
        Assert.Contains("file tools of the MCP server named liveai", text);
        Assert.Contains("unless it starts with .liveai-session", text);
    }

    [Fact]
    public void Guidance_WithExternalServersNamesThemAndAllowsTheirTools()
    {
        PromptSessionRecord record = Record(builder => builder.McpServers = new Dictionary<string, PromptMcpServer> { ["db"] = PromptMcpServer.Http("http://localhost:1/mcp"), ["git"] = PromptMcpServer.Stdio("git-mcp") });

        Assert.Contains("MCP servers named db, git", ((ToolEndpoint?)null).Guidance(record));
        Assert.DoesNotContain("You have no tools", ((ToolEndpoint?)null).Guidance(record));
        Assert.Contains("MCP servers named db, git", Endpoint().Guidance(record));
        Assert.Contains("MCP servers named db, git", Endpoint(true).Guidance(record));
    }

    [Fact]
    public void Guidance_WithInstructionsAppendsThemAfterTheAccessText()
    {
        string text = Endpoint().Guidance(Record(builder => builder.Instructions = "Answer in French."));

        Assert.EndsWith("\n\nInstructions from the user:\nAnswer in French.", text);
        Assert.StartsWith("You have no shell", text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Guidance_WithoutRealInstructionsAddsNothing(string? instructions)
        => Assert.DoesNotContain("Instructions from the user", ((ToolEndpoint?)null).Guidance(Record(builder => builder.Instructions = instructions)));
}
