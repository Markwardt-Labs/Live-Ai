namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSessionRulesTests
{
    private readonly PromptSessionRules rules = new(["read_file"]);

    private PromptTool Tool(string name)
        => PromptTool.Create<Word, string>(name, "A tool.", (input, _) => Task.FromResult(input.Text));

    [Fact]
    public void Check_TakesWhatIsNotSetAndWhatIsAllowed()
    {
        rules.Check(new PromptSessionOptions());
        rules.Check(new PromptSessionOptions { Tools = [Tool("one"), Tool("two")], McpServers = new Dictionary<string, PromptMcpServer> { ["db"] = PromptMcpServer.Http("https://example.com") }, Delegation = PromptDelegation.Open });
        rules.Check(new PromptSessionOptions { Labels = new Dictionary<string, string> { ["user"] = string.Empty }, IdleRelease = Timeout.InfiniteTimeSpan });
        rules.Check(new PromptSessionOptions { IdleRelease = TimeSpan.FromDays(49) });
    }

    [Fact]
    public void Check_RefusesEveryPartThatIsNotAllowed()
    {
        PromptSessionOptions[] refused =
        [
            new() { Delegation = (PromptDelegation)99 },
            new() { Tools = [Tool("one"), Tool("ONE")] },
            new() { Tools = [Tool("read_file")] },
            new() { Tools = [null!] },
            new() { McpServers = new Dictionary<string, PromptMcpServer> { ["liveai"] = PromptMcpServer.Http("https://example.com") } },
            new() { McpServers = new Dictionary<string, PromptMcpServer> { ["db"] = PromptMcpServer.Http("ftp://example.com") } },
            new() { Helpers = [new PromptHelper { Name = "a b", Description = "d", Setup = new ClaudeSetup() }] },
            new() { Storage = new PromptStorageSettings { FileLimit = -1 } },
            new() { Labels = new Dictionary<string, string> { [" "] = "x" } },
            new() { Labels = new Dictionary<string, string> { ["x"] = null! } },
            new() { IdleRelease = TimeSpan.Zero },
            new() { IdleRelease = TimeSpan.FromMilliseconds(-2) },
            new() { IdleRelease = TimeSpan.FromDays(60) }
        ];

        Assert.All(refused, options => Assert.ThrowsAny<ArgumentException>(() => rules.Check(options)));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    public void CheckAccess_RefusesAShellWhereTheWorkspaceIsNotToBeChanged(bool shell, bool writes, bool taken)
    {
        if (taken)
        {
            rules.CheckAccess(shell, writes);
        }
        else
        {
            PromptAssert.Refuses(PromptFailureKind.Configuration, () => rules.CheckAccess(shell, writes), "shell_writes");
        }
    }

    private sealed record Word(string Text);

    [Theory]
    [InlineData("X-Key", "a$5 {b} %c", true)]
    [InlineData("X Key", "q#9", false)]
    [InlineData("X-Key", "a\nb", false)]
    [InlineData("X-Key", "\u00e9", false)]
    [InlineData("X-Key", "a$HOME", false)]
    [InlineData("X-Key", "${HOME}", false)]
    [InlineData("X-Key", "{env:HOME}", false)]
    [InlineData("X-Key", "{file:/etc/hosts}", false)]
    public void AHeader_IsWhatEveryToolSendsAsItIs(string name, string value, bool isAllowed)
    {
        PromptMcpServer server = PromptMcpServer.Http("https://example.com") with { Headers = new Dictionary<string, string> { [name] = value } };

        if (isAllowed)
        {
            rules.CheckServer("db", server);
        }
        else
        {
            Assert.DoesNotContain(value, Assert.Throws<ArgumentException>(() => rules.CheckServer("db", server)).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Headers_AreOnlyForAnAddressAndNameEachOnce()
    {
        Dictionary<string, string> authorization = new() { ["authorization"] = "Basic x" };

        rules.CheckServer("db", PromptMcpServer.Http("https://example.com") with { Headers = authorization });
        Assert.Throws<ArgumentException>(() => rules.CheckServer("db", PromptMcpServer.Http("https://example.com", "TOKEN") with { Headers = authorization }));
        Assert.Throws<ArgumentException>(() => rules.CheckServer("db", PromptMcpServer.Stdio("tool") with { Headers = authorization }));
        Assert.Throws<ArgumentException>(() => rules.CheckServer("db", PromptMcpServer.Http("https://example.com") with { Headers = new Dictionary<string, string> { ["A"] = "1", ["a"] = "2" } }));
    }
}
