namespace Markwardt.LiveAi.Tests.Integration;

public sealed class StoragePoolTests : IDisposable
{
    private readonly TempFolder temp = new();

    private string Session => temp.Combine("0123456789abcdef0123456789abcdef");

    public void Dispose()
        => temp.Dispose();

    private string Leave()
    {
        string inner = Directory.CreateDirectory(Path.Combine(Session, "temp/cache")).FullName;
        File.WriteAllText(Path.Combine(inner, "old.txt"), "x");
        File.WriteAllText(Path.Combine(Session, "live"), string.Empty);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(inner, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        return inner;
    }

    [Fact]
    public void ClearOrphans_RemovesReadOnlyLeftovers()
    {
        Leave();

        StoragePool.ClearOrphans(temp.Path);

        Assert.False(Directory.Exists(Session));
    }

    [Fact]
    public void TryClear_OfAHeldFolder_LeavesIt()
    {
        using IFileLock held = StoragePool.Hold(Session);

        Assert.False(StoragePool.TryClear(Session));
        Assert.True(File.Exists(Path.Combine(Session, "live")));
    }

    [Fact]
    public async Task Hold_WhileOthersClearTheFolder_AlwaysGetsAFolderThatStays()
    {
        using CancellationTokenSource stop = new();
        Task clearing = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                StoragePool.TryClear(Session);
                Thread.Sleep(1);
            }
        });

        for (int round = 0; round < 300; round++)
        {
            using IFileLock held = StoragePool.Hold(Session);
            Assert.True(File.Exists(Path.Combine(Session, "live")));
            await Task.Yield();
            Assert.True(File.Exists(Path.Combine(Session, "live")));
        }

        await stop.CancelAsync();
        await clearing;
    }

    [Fact]
    public async Task WhatAnEarlierSessionLeft_IsOutOfTheWayAtOnceAndGoneWhenThePoolCloses()
    {
        Leave();
        StoragePool pool = TestStorage.Pool(Session);

        string folder = pool.Folder("temp")!;

        Assert.Empty(Directory.GetFileSystemEntries(folder));
        await pool.DisposeAsync();
        Assert.False(Directory.Exists(Session));
    }
}
