namespace Markwardt.LiveAi.Tests.Integration;

public sealed class FileLockTests : IDisposable
{
    private readonly TempFolder temp = new();

    private string Path => temp.Combine("live");

    public void Dispose()
        => temp.Dispose();

    [Fact]
    public void TryTake_OfAHeldFile_GivesNothingUntilItIsLetGo()
    {
        using (FileLock.TryTake(Path))
        {
            Assert.Null(FileLock.TryTake(Path));
        }

        using IFileLock? again = FileLock.TryTake(Path);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task TryTake_WhileOthersTakeAndRemoveTheFile_NeverGivesItToTwo()
    {
        int holders = 0;
        int most = 0;
        int taken = 0;

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (int round = 0; round < 2000; round++)
            {
                using IFileLock? held = FileLock.TryTake(Path);

                if (held is null)
                {
                    continue;
                }

                int now = Interlocked.Increment(ref holders);
                InterlockedMax(ref most, now);
                Interlocked.Increment(ref taken);
                Thread.SpinWait(50);
                Interlocked.Decrement(ref holders);
                held.Remove();
            }
        })));

        Assert.True(taken > 0);
        Assert.Equal(1, most);
    }

    private void InterlockedMax(ref int target, int value)
    {
        int known = Volatile.Read(ref target);

        while (value > known && Interlocked.CompareExchange(ref target, value, known) is int seen && seen != known)
        {
            known = seen;
        }
    }
}
