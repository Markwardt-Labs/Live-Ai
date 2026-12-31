namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ToolVersionTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    // Answers the test prompt and the prompts of a session after saying its version, and counts how often it was asked for that.
    private ClaudeEngine Claude(string version)
    {
        File.WriteAllText(temp.Combine("version"), version);
        return new ClaudeEngine(temp.Script("claude", """
            if [ "$1" = "--version" ]; then echo asked >> "$PWD/asked"; cat "$PWD/version"; exit 0; fi
            case " $* " in *" /usage "*) exit 0;; *" --input-format "*) ;; *) echo '{"type":"result","is_error":false,"session_id":"s"}'; exit 0;; esac
            while IFS= read -r line; do
              echo '{"type":"assistant","message":{"content":[{"type":"text","text":"hi"}]}}'
              echo '{"type":"result","is_error":false,"session_id":"s"}'
            done
            """), temp.Combine("state"));
    }

    private int Asked()
        => File.ReadAllLines(temp.Combine("asked")).Length;

    [Theory]
    [InlineData("2.1.358 (Claude Code)", "2.1.358")]
    [InlineData("codex-cli 0.180.0", "0.180.0")]
    [InlineData("opencode v2.2.5", "2.2.5")]
    [InlineData("something else", null)]
    public async Task ReadVersionFindsTheNumber(string printed, string? expected)
        => Assert.Equal(expected, (await Claude(printed).ReadVersion())?.ToString());

    [Fact]
    public async Task ReadVersionAsksOnceUnlessAskedAgain()
    {
        ClaudeEngine engine = Claude("2.1.358");

        await engine.ReadVersion();
        await engine.ReadVersion();
        Assert.Equal(1, Asked());

        await engine.ReadVersion(true);
        Assert.Equal(2, Asked());
    }

    [Fact]
    public async Task ReadVersionOfAMissingToolGivesNothing()
    {
        Assert.Null(await new ClaudeEngine(temp.Combine("missing"), temp.Combine("state")).ReadVersion());
        Assert.Null(await new CodexEngine(temp.Combine("missing"), temp.Combine("state")).ReadVersion());
        Assert.Null(await new OpenCodeEngine(temp.Combine("missing"), []).ReadVersion());
    }

    [Theory]
    [InlineData("2.1.355")]
    [InlineData("9.0.0")]
    public async Task TestReportsTheVersionsAndAllowsASupportedOrNewerOne(string version)
    {
        PromptTestResult result = await TestServices.Make(Claude(version), temp.Combine("data")).Test();

        Assert.True(result.IsAvailable, result.Error);
        Assert.Equal((new Version(version), new Version(2, 1, 355), new Version(2, 1, 358)), (result.Version, result.LowestVersion, result.TestedVersion));
    }

    [Fact]
    public async Task TestRefusesATooOldTool()
    {
        PromptTestResult result = await TestServices.Make(Claude("2.0.1"), temp.Combine("data")).Test();

        Assert.False(result.IsAvailable);
        Assert.Equal("Claude Code 2.0.1 is not supported: version 2.1.355 or newer is needed.", result.Error);
        Assert.Equal(new Version(2, 0, 1), result.Version);
    }

    [Fact]
    public async Task PromptOnATooOldToolFailsAndWorksOnceItIsUpdated()
    {
        ClaudeEngine engine = Claude("2.0.1");
        await using IPromptSession session = temp.Track(await TestServices.Make(engine, temp.Combine("data")).Create());

        PromptSessionException exception = await Assert.ThrowsAnyAsync<PromptSessionException>(() => session.Request("hello"));
        Assert.Contains("2.0.1 is not supported", exception.Message, StringComparison.Ordinal);

        await File.WriteAllTextAsync(temp.Combine("version"), "2.1.358");
        Assert.Equal("hi", await session.Request("hello"));
    }

    [Fact]
    public async Task TraceLogsTypesAndSizesAndNothingThatWasSaid()
    {
        ListLogger logger = new();
        await using IPromptSession session = temp.Track(await TestServices.Make(Claude("2.1.358"), temp.Combine("data"), logger).Create());

        await session.Request("a secret");

        IReadOnlyList<string> traced = [.. logger.Entries.Where(entry => entry.Level == LogLevel.Trace).Select(entry => entry.Message)];
        Assert.Contains(traced, message => message.Contains("sent user (", StringComparison.Ordinal));
        Assert.Contains(traced, message => message.Contains("received result (", StringComparison.Ordinal));
        Assert.All(logger.Entries, entry => Assert.DoesNotContain("secret", entry.Message, StringComparison.Ordinal));
    }
}
