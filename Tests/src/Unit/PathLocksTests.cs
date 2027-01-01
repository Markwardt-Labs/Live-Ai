namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PathLocksTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly PathLocks locks = new();

    public void Dispose()
        => temp.Dispose();

    [Fact]
    public async Task APathIsHeldByOneAtATimeAndForgottenAfterwards()
    {
        MemoryStore store = new();
        IDisposable first = await locks.Hold(store, ["a"]);

        Task<IDisposable> second = locks.Hold(store, ["b/../a"]);
        using IDisposable other = await locks.Hold(store, ["b"]);
        using IDisposable elsewhere = await locks.Hold(new MemoryStore(), ["a"]);

        Assert.False(second.IsCompleted);
        first.Dispose();
        first.Dispose();
        (await second).Dispose();
        Assert.Equal(2, locks.Count);
    }

    [Fact]
    public async Task ACancelledWaitLetsGoOfWhatItAlreadyHeld()
    {
        MemoryStore store = new();
        IDisposable held = await locks.Hold(store, ["b"]);
        using CancellationTokenSource cancel = new();
        Task<IDisposable> waiting = locks.Hold(store, ["a", "b"], cancel.Token);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        (await locks.Hold(store, ["a"])).Dispose();
        held.Dispose();
        Assert.Equal(0, locks.Count);
    }

    [Fact]
    public async Task TwoThatNeedTheSamePathsInAnotherOrderDoNotWaitForEachOther()
    {
        MemoryStore store = new();

        await Task.WhenAll(Enumerable.Range(0, 200).Select(index => Task.Run(async () =>
        {
            using IDisposable held = await locks.Hold(store, index % 2 == 0 ? ["a", "b"] : ["b", "a"]);
            await Task.Yield();
        }))).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(0, locks.Count);
    }

    [Fact]
    public async Task EveryWayToAFileOnDiskIsTheSamePath()
    {
        Directory.CreateDirectory(temp.Combine("real"));
        Directory.CreateSymbolicLink(temp.Combine("link"), temp.Combine("real"));
        DiskStore disk = new(temp.Path);
        IStore mounted = new CurrentStore(() => new MountedStore(new GrantedStore(disk, new DiskStore(temp.Path, false), new ReadGrants()), new Dictionary<string, IStore> { ["mount"] = new DiskStore(temp.Combine("real")) }));

        Assert.Equal((null, temp.Combine("real/a.txt")), disk.IdentifyPath("link/a.txt"));
        Assert.Equal(disk.IdentifyPath("real/a.txt"), mounted.IdentifyPath("link/a.txt"));
        Assert.Equal(disk.IdentifyPath("real/a.txt"), mounted.IdentifyPath("mount/a.txt"));
        Assert.Equal(disk.IdentifyPath("real/a.txt"), mounted.IdentifyPath(temp.Combine("real/a.txt")));
    }

    [Fact]
    public async Task EditsOfOneFileFromTwoSessionsAreAllKept()
    {
        int count = 40;
        File.WriteAllText(temp.Combine("a.txt"), string.Concat(Enumerable.Range(0, count).Select(index => $"<{index}>\n")));
        PromptTool[] edits = [.. Enumerable.Range(0, 2).Select(_ => new FileTools().Create(new DiskStore(temp.Path)).Single(tool => tool.Name == "edit_file"))];

        await Task.WhenAll(Enumerable.Range(0, count).Select(index => Task.Run(() => edits[index % 2].Run(JsonSerializer.SerializeToElement(new { path = "a.txt", old_string = $"<{index}>", new_string = $"[{index}]" }), CancellationToken.None))));

        Assert.Equal(string.Concat(Enumerable.Range(0, count).Select(index => $"[{index}]\n")), File.ReadAllText(temp.Combine("a.txt")));
    }
}
