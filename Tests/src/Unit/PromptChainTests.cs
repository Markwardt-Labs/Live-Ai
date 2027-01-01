namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptChainTests
{
    private readonly PromptChain chain = new();

    private readonly Mock<IPromptEngine> engine = new();

    [Theory]
    [InlineData(null, "one|answer one")]
    [InlineData("aa", "two|answer two")]
    [InlineData("bb", "three")]
    public async Task ASharedConversationIsSplitAtItsHandovers(string? handover, string expected)
    {
        Stored(
            Input("one", 0),
            Reply("answer one", 1),
            Input("<session-handover id=\"aa\">\nbefore\n</session-handover>\n\ntwo", 2),
            Reply("answer two", 3),
            Input("<session-handover id=\"bb\">\nmore\n</session-handover>\n\nthree", 4));

        List<PromptHistoryEntry> read = await Read(new() { Provider = PromptProvider.Claude, AiSessionId = "s", Handover = handover }, true);

        Assert.Equal(expected, string.Join('|', read.Select(entry => entry.Text).Reverse()));
        Assert.All(read, entry => Assert.Equal(3, entry.Point.Part));
    }

    [Fact]
    public async Task ASessionThatWasNeverMovedIsReadAsItIs()
    {
        Stored(Input("<session-handover id=\"aa\">x</session-handover>", 0));

        PromptHistoryEntry entry = Assert.Single(await Read(new() { Provider = PromptProvider.Claude, AiSessionId = "s" }, false));

        Assert.Equal("<session-handover id=\"aa\">x</session-handover>", entry.Text);
    }

    [Fact]
    public async Task ASegmentWithoutAConversationHoldsNothing()
        => Assert.Empty(await Read(new() { Provider = PromptProvider.Claude }, true));

    [Fact]
    public async Task ASharedConversationIsReadFromAPointToo()
    {
        PromptHistoryEntry[] stored =
        [
            Input("one", 0),
            Reply("answer one", 1),
            Input("<session-handover id=\"aa\">\nbefore\n</session-handover>\n\ntwo", 2),
            Reply("answer two", 3),
            Input("three", 4)
        ];
        engine.Setup(mock => mock.ReadHistory("s", It.IsAny<PromptHistoryPoint?>(), It.IsAny<CancellationToken>())).Returns((string _, PromptHistoryPoint? before, CancellationToken _) => stored.Where(entry => entry.Point.IsBefore(before)).Reverse().ToAsyncEnumerable());
        PromptSegment segment = new() { Provider = PromptProvider.Claude, AiSessionId = "s", Handover = "aa" };

        List<PromptHistoryEntry> all = await Read(segment, true);

        Assert.Equal(["three", "answer two", "two"], all.Select(entry => entry.Text));

        for (int index = 0; index < all.Count; index++)
        {
            Assert.Equal(all.Skip(index + 1), await chain.Read(engine.Object, segment, 3, true, all[index].Point).ToListAsync());
        }
    }

    private void Stored(params PromptHistoryEntry[] oldestFirst)
        => engine.Setup(mock => mock.ReadHistory("s", It.IsAny<PromptHistoryPoint?>(), It.IsAny<CancellationToken>())).Returns(oldestFirst.Reverse().ToAsyncEnumerable());

    private async Task<List<PromptHistoryEntry>> Read(PromptSegment segment, bool moved)
        => await chain.Read(engine.Object, segment, 3, moved).ToListAsync();

    private PromptHistoryEntry Input(string text, long position)
        => new() { Event = new PromptInputEvent { Text = text }, Point = new PromptHistoryPoint(position) };

    private PromptHistoryEntry Reply(string text, long position)
        => new() { Event = new PromptMessageEvent { Text = text }, Point = new PromptHistoryPoint(position) };
}
