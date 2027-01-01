namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Stands in for <c>copilot --headless --stdio</c> with a <see cref="CopilotStandInServer" />.
/// </summary>
internal sealed class CopilotStandIn : ProviderHarness
{
    private readonly CopilotEngine engine;

    public CopilotStandIn()
        => engine = new CopilotEngine(Temp.Script("copilot", $"""
            case "$*" in *--version*) exit 0 ;; esac
            echo $$ >> "$PWD/pids.txt"
            printf '%s\n' "$@" > "$PWD/args.txt"
            exec dotnet '{typeof(HostProgram).Assembly.Location}' copilot-stand-in "$PWD"
            """), Temp.Combine("copilot-state"));

    public override IPromptEngine Engine => engine;

    public override string Asked => File.ReadAllText(Temp.Combine("model.txt"));

    public override PromptSetup Setup(string workspace)
        => new CopilotSetup { WorkspacePath = workspace, ApiKey = "key" };

    public override Task CheckLongResults(IPromptSession session)
    {
        Assert.False(SessionParameters().GetProperty("largeOutput").GetProperty("enabled").GetBoolean());
        return Task.CompletedTask;
    }

    public override HostedSession Host(string workspace)
        => new() { Provider = PromptProvider.Copilot, IsInstalled = false, Command = Temp.Combine("copilot"), State = Temp.Combine("copilot-state"), Setup = Setup(workspace), Data = Temp.Combine("data"), Busy = Temp.Combine("busy") };

    public override string Given()
        => File.ReadAllText(Temp.Combine("inputs.txt"));

    public override IReadOnlyList<string> Seen()
        => File.ReadAllLines(Temp.Combine("seen.txt"));

    public override Task CheckOwnSearch(IPromptSession session, RecordingSearch search)
        => CheckLockdown();

    public override Task CheckLockdown()
    {
        JsonElement parameters = SessionParameters();

        Assert.Equal(["mcp:*"], parameters.GetProperty("availableTools").EnumerateArray().Select(tool => tool.GetString()));
        Assert.Contains("github-mcp-server", parameters.GetProperty("disabledMcpServers").EnumerateArray().Select(server => server.GetString()));
        Assert.False(parameters.GetProperty("hooks").GetBoolean());
        Assert.False(parameters.GetProperty("enableConfigDiscovery").GetBoolean());
        return Task.CompletedTask;
    }

    private JsonElement SessionParameters()
    {
        string request = File.ReadLines(Temp.Combine("inputs.txt")).Last(line => line.Contains("\"method\":\"session.create\"", StringComparison.Ordinal) || line.Contains("\"method\":\"session.resume\"", StringComparison.Ordinal));
        using JsonDocument document = JsonDocument.Parse(request);
        return document.RootElement.GetProperty("params").Clone();
    }
}
