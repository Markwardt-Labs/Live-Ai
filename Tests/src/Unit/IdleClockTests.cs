namespace Markwardt.LiveAi.Tests.Unit;

public sealed class IdleClockTests : IDisposable
{
    private readonly ManualTime time = new();

    private readonly IdleClock clock;

    private TimeSpan? limit = TimeSpan.FromMinutes(5);

    private int ended;

    public IdleClockTests()
        => clock = new IdleClock(time, () => limit, () => ended++);

    public void Dispose()
        => clock.Dispose();

    [Fact]
    public void ItTellsOnceWhenNothingWasDoneForTheTime()
    {
        clock.Touch();
        time.Advance(TimeSpan.FromMinutes(4));
        clock.Touch();
        time.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal((0, false), (ended, clock.IsOver));

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal((1, true), (ended, clock.IsOver));
        time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, ended);

        clock.Touch();
        Assert.False(clock.IsOver);
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(2, ended);
    }

    [Fact]
    public void AChangedTimeCountsFromWhatWasLastDone()
    {
        limit = null;
        clock.Touch();
        time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal((0, false, 0), (ended, clock.IsOver, time.CreatedTimers));

        limit = TimeSpan.FromMinutes(15);
        clock.Reset();
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, ended);

        clock.Touch();
        limit = null;
        clock.Reset();
        time.Advance(TimeSpan.FromDays(1));
        Assert.Equal((1, false), (ended, clock.IsOver));
    }

    [Fact]
    public void ATimeThatIsOverAlreadyTellsAtOnceAndADisposedOneNever()
    {
        clock.Touch();
        time.Advance(TimeSpan.FromMinutes(3));
        limit = TimeSpan.FromMinutes(1);
        clock.Reset();
        time.Advance(TimeSpan.Zero);
        Assert.Equal(1, ended);

        clock.Touch();
        clock.Dispose();
        clock.Touch();
        time.Advance(TimeSpan.FromDays(1));
        Assert.Equal((1, false), (ended, clock.IsOver));
    }
}
