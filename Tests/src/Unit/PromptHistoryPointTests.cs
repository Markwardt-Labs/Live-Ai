namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptHistoryPointTests
{
    [Fact]
    public void Points_AreOrderedByPositionAndThenByIndex()
    {
        PromptHistoryPoint early = new(10, 2);
        PromptHistoryPoint sameRecord = new(10, 3);
        PromptHistoryPoint later = new(20);

        Assert.True(early.CompareTo(sameRecord) < 0);
        Assert.True(later.CompareTo(sameRecord) > 0);
        Assert.Equal(0, early.CompareTo(new PromptHistoryPoint(10, 2)));
        Assert.Equal(new PromptHistoryPoint(10, 2), early);
    }

    [Fact]
    public void Points_AreOrderedByPartOfTheSessionBeforeAnythingElse()
        => Assert.True(new PromptHistoryPoint(100, 3).CompareTo(new PromptHistoryPoint(1, 0, 1)) < 0);

    [Fact]
    public async Task NewerThan_GivesWhatCameAfterAPoint()
    {
        FakePromptSession session = new FakePromptSession().Reply("a").Reply("b");
        await session.Request("first");
        await session.Request("second");
        PromptHistoryPoint first = (await session.GetHistory().ToListAsync()).Single(entry => entry.Text == "first").Point;

        Assert.Equal(["b", "second", "a"], await session.GetHistory().NewerThan(first).Select(entry => entry.Text).ToListAsync());
    }
}
