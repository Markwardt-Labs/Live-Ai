namespace Markwardt.LiveAi.Tests.Integration;

public sealed class SessionTempTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly ManualTime time = new();

    private readonly List<StoragePool> pools = [];

    private readonly List<SessionTemp> made = [];

    private readonly List<string> reports = [];

    private string Workspace => temp.Combine("work");

    private string Data => temp.Combine("data/0123456789abcdef0123456789abcdef");

    private string Shared => temp.Combine("shared");

    private string Folder => System.IO.Path.Combine(Data, "temp");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Workspace);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (SessionTemp item in made)
        {
            item.Dispose();
        }

        foreach (StoragePool pool in pools)
        {
            await pool.DisposeAsync();
        }

        temp.Dispose();
    }

    private SessionTemp Make(string? data = null, TimeSpan? retention = null, bool noData = false)
    {
        StoragePool pool = new(time, new PromptStorageSettings { Retention = retention ?? TimeSpan.FromMinutes(10) }, noData ? null : data ?? Data, reports.Add);
        pools.Add(pool);
        SessionTemp item = new(pool, () => Workspace, Shared);
        made.Add(item);
        return item;
    }

    private string Put(SessionTemp item, string relative, string text = "x")
    {
        string path = System.IO.Path.Combine(item.Make()!, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private IStore Files(SessionTemp item)
        => new MountedStore(DiskStore.Open(Workspace), new Dictionary<string, IStore> { [".liveai-temp"] = new SessionTempStore(item) });

    [Fact]
    public void BeforeItIsUsed_ThereIsNoFolder()
    {
        SessionTemp item = Make();

        Assert.Null(item.Existing);
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void Make_MakesTheFolderInTheSessionsDataFolderForItsOwnerOnly_AndNothingInTheWorkspace()
    {
        SessionTemp item = Make();

        Assert.Equal(Folder, item.Make());
        Assert.Equal(Folder, item.Existing);
        Assert.True(File.Exists(System.IO.Path.Combine(Data, "live")));
        Assert.Empty(Directory.GetFileSystemEntries(Workspace));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Folder));
        }
    }

    [Fact]
    public void AFolderThatWasRemoved_IsMadeAgain()
    {
        SessionTemp item = Make();
        item.Make();
        Directory.Delete(Folder, true);

        Assert.Null(item.Existing);
        using ICommandHold command = item.Command();

        Assert.Equal(Folder, command.TempFolder);
        Assert.True(Directory.Exists(Folder));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileOrALinkPutInItsPlace_IsReplacedWithoutTouchingWhatTheLinkLeadsTo(bool link)
    {
        SessionTemp item = Make();
        item.Make();
        Directory.Delete(Folder, true);
        string outside = temp.Combine("outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(System.IO.Path.Combine(outside, "theirs.txt"), "mine");

        if (link)
        {
            Directory.CreateSymbolicLink(Folder, outside);
        }
        else
        {
            File.WriteAllText(Folder, "not a folder");
        }

        Assert.Null(item.Existing);
        Assert.Equal(Folder, item.Make());

        Assert.Null(new DirectoryInfo(Folder).LinkTarget);
        Assert.Empty(Directory.GetFileSystemEntries(Folder));
        Assert.True(File.Exists(System.IO.Path.Combine(outside, "theirs.txt")));
    }

    [Theory]
    [InlineData("inside")]
    [InlineData("unusable")]
    [InlineData("none")]
    public void WhenTheDataFolderCannotTakeIt_ItIsUnderTheSharedFolder(string data)
    {
        File.WriteAllText(temp.Combine("file"), string.Empty);
        SessionTemp item = Make(data == "inside" ? System.IO.Path.Combine(Workspace, "data/0123456789abcdef0123456789abcdef") : temp.Combine("file/session"), noData: data == "none");

        string folder = item.Make()!;

        Assert.StartsWith(Shared + System.IO.Path.DirectorySeparatorChar, folder);
        Assert.Empty(Directory.GetFileSystemEntries(Workspace));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        }

        item.Dispose();

        // The look for leftovers that making the folder began can hold the lock for a moment, and then it is the one that removes the folder.
        Assert.True(SpinWait.SpinUntil(() => Directory.GetFileSystemEntries(Shared).Length == 0, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task WhileOthersClearTheSharedFolder_ItIsAlwaysMade()
    {
        using CancellationTokenSource stop = new();
        Task clearing = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                SessionTemp.ClearOrphans(Shared);
            }
        });

        for (int round = 0; round < 200; round++)
        {
            SessionTemp item = Make(temp.Combine("file/session"), noData: true);
            Assert.NotNull(item.Make());
            item.Dispose();
        }

        await stop.CancelAsync();
        await clearing;
    }

    [Fact]
    public void ADataFolderThatIsALinkIntoTheWorkspace_CountsAsInsideIt()
    {
        Directory.CreateDirectory(System.IO.Path.Combine(Workspace, "real"));
        Directory.CreateSymbolicLink(temp.Combine("alias"), System.IO.Path.Combine(Workspace, "real"));

        string folder = Make(temp.Combine("alias/0123456789abcdef0123456789abcdef")).Make()!;

        Assert.StartsWith(Shared + System.IO.Path.DirectorySeparatorChar, folder);
    }

    [Fact]
    public void ASharedFolderThatIsALink_IsNotUsed()
    {
        Directory.CreateDirectory(temp.Combine("elsewhere"));
        Directory.CreateSymbolicLink(Shared, temp.Combine("elsewhere"));
        SessionTemp item = Make(noData: true);

        Assert.Null(item.Make());
        Assert.Null(item.Make());
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("elsewhere")));
        Assert.Single(reports);
    }

    [Fact]
    public void WhatACrashedSessionLeft_IsRemovedWithItsStorage()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(System.IO.Path.Combine(Folder, "old.txt"), "x");
        File.WriteAllText(System.IO.Path.Combine(Data, "live"), string.Empty);

        StoragePool.ClearOrphans(temp.Combine("data"));

        Assert.False(Directory.Exists(Data));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALinkInPlaceOfTheFolder_IsNotFollowedWhenTheStorageIsRemoved(bool crashed)
    {
        string outside = temp.Combine("outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(System.IO.Path.Combine(outside, "theirs.txt"), "mine");
        SessionTemp item = Make();

        if (crashed)
        {
            Directory.CreateDirectory(Data);
            Directory.CreateSymbolicLink(Folder, outside);
            StoragePool.ClearOrphans(temp.Combine("data"));
        }
        else
        {
            item.Make();
            Directory.Delete(Folder);
            Directory.CreateSymbolicLink(Folder, outside);
            item.Dispose();
        }

        Assert.False(Directory.Exists(Folder));
        Assert.True(File.Exists(System.IO.Path.Combine(outside, "theirs.txt")));
    }

    [Fact]
    public void WhatALiveSessionHas_IsNotRemovedWithTheAbandonedStorage()
    {
        string path = Put(Make(), "a.txt");

        StoragePool.ClearOrphans(temp.Combine("data"));

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Sweep_RemovesEntriesNotUsedForTheRetentionAndKeepsTheOthers()
    {
        SessionTemp item = Make();
        string idle = Put(item, "idle.txt", "idle");
        string busy = Put(item, "busy.txt", "busy");
        string inner = Put(item, "dir/inner.txt");
        item.Sweep();

        time.Advance(TimeSpan.FromMinutes(6));
        File.WriteAllText(busy, "busy and changed");
        item.Sweep();
        time.Advance(TimeSpan.FromMinutes(6));
        item.Sweep();

        Assert.False(File.Exists(idle));
        Assert.False(Directory.Exists(System.IO.Path.GetDirectoryName(inner)));
        Assert.True(File.Exists(busy));
    }

    [Fact]
    public void Sweep_CountsATouchAsUse()
    {
        SessionTemp item = Make();
        string kept = Put(item, "kept.txt");
        item.Sweep();

        time.Advance(TimeSpan.FromMinutes(8));
        item.Touch("kept.txt");
        time.Advance(TimeSpan.FromMinutes(8));
        item.Sweep();

        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void Sweep_WhileACommandRuns_RemovesNothing_AndAfterItEndsTheEntriesCountAsUsed()
    {
        SessionTemp item = Make();
        string path = Put(item, "a.txt");
        item.Sweep();

        ICommandHold command = item.Command();
        time.Advance(TimeSpan.FromHours(2));
        item.Sweep();
        Assert.True(File.Exists(path));

        command.Dispose();
        item.Sweep();
        Assert.True(File.Exists(path));

        time.Advance(TimeSpan.FromMinutes(11));
        item.Sweep();
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Sweep_RemovesAnUnusedFolderThatIsReadOnly()
    {
        SessionTemp item = Make();
        string folder = System.IO.Path.GetDirectoryName(Put(item, "cache/mod/a.txt"))!;

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        item.Sweep();
        time.Advance(TimeSpan.FromMinutes(11));
        item.Sweep();

        Assert.Empty(Directory.GetFileSystemEntries(Folder));
        Assert.Empty(Directory.GetFileSystemEntries(System.IO.Path.Combine(Data, StoragePool.RemovedName)));
        Assert.Empty(reports);
    }

    [Fact]
    public async Task Commands_AreCountedWhileSweepsRun_AndKeepWhatTheyUse()
    {
        SessionTemp item = Make();

        for (int index = 0; index < 200; index++)
        {
            Put(item, $"old/{index}/a.txt");
        }

        using CancellationTokenSource stop = new();
        Task sweeping = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                item.Sweep();
            }
        });

        for (int round = 0; round < 50; round++)
        {
            using ICommandHold command = item.Command();
            string path = System.IO.Path.Combine(command.TempFolder!, "work.txt");
            await File.WriteAllTextAsync(path, $"{round}");
            time.Advance(TimeSpan.FromMinutes(11));
            Assert.True(File.Exists(path));
        }

        await stop.CancelAsync();
        await sweeping;
    }

    [Fact]
    public void TheTimerOfThePool_SweepsOnItsOwn()
    {
        SessionTemp item = Make(retention: TimeSpan.FromMinutes(4));
        string path = Put(item, "a.txt");

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(File.Exists(path));
        time.Advance(TimeSpan.FromMinutes(5));

        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Dispose_RemovesTheFolder_AndThereIsNoneAfterwards()
    {
        SessionTemp item = Make();
        Put(item, "a.txt");

        item.Dispose();

        Assert.False(Directory.Exists(Folder));
        Assert.Null(item.Make());
        Assert.Null(item.Command().TempFolder);
    }

    [Fact]
    public async Task TheFileTools_ReadAMissingFolderAsEmptyWithoutMakingIt()
    {
        SessionTemp item = Make();
        IStore files = Files(item);

        Assert.Empty(await files.List(".liveai-temp", true).ToListAsync());
        Assert.True(await files.IsFolder(".liveai-temp"));
        Assert.Equal(0, await files.GetSize(".liveai-temp"));
        await Assert.ThrowsAsync<FileNotFoundException>(() => files.ReadText(".liveai-temp/a.txt"));
        await Assert.ThrowsAsync<FileNotFoundException>(() => files.Delete(".liveai-temp/a.txt"));
        Assert.False(Directory.Exists(Folder));

        await files.WriteText(".liveai-temp/sub/a.txt", "x");

        Assert.Equal("x", await File.ReadAllTextAsync(System.IO.Path.Combine(Folder, "sub/a.txt")));
        Assert.Empty(Directory.GetFileSystemEntries(Workspace));
    }

    [Fact]
    public async Task ALinkInTheFolderThatLeadsOut_IsRefused()
    {
        SessionTemp item = Make();
        File.WriteAllText(temp.Combine("secret.txt"), "secret");
        Directory.CreateSymbolicLink(System.IO.Path.Combine(item.Make()!, "out"), temp.Path);
        IStore files = Files(item);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => files.ReadText(".liveai-temp/out/secret.txt"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => files.WriteText(".liveai-temp/out/secret.txt", "changed"));
        Assert.Equal("secret", await File.ReadAllTextAsync(temp.Combine("secret.txt")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AScriptCopiedOrMovedBetweenTheWorkspaceAndTheFolder_CanStillBeRun(bool move)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        SessionTemp item = Make();
        IStore files = Files(item);
        string script = System.IO.Path.Combine(Workspace, "run.sh");
        File.WriteAllText(script, "#!/bin/sh\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);

        await (move ? files.Move("run.sh", ".liveai-temp/run.sh") : files.Copy("run.sh", ".liveai-temp/run.sh"));
        await (move ? files.Move(".liveai-temp/run.sh", "back.sh") : files.Copy(".liveai-temp/run.sh", "back.sh"));

        Assert.True(File.GetUnixFileMode(System.IO.Path.Combine(Workspace, "back.sh")).HasFlag(UnixFileMode.UserExecute));
    }
}
