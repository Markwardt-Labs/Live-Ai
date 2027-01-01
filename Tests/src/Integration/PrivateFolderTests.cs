namespace Markwardt.LiveAi.Tests.Integration;

public sealed class PrivateFolderTests : IDisposable
{
    private readonly TempFolder temp = new();

    private string Shared => temp.Combine("shared");

    public void Dispose()
        => temp.Dispose();

    [Fact]
    public async Task Write_MakesAFolderOnlyThisUserCanReachAndDisposingRemovesIt()
    {
        PrivateFolder folder = new(Shared);
        Assert.Null(folder.Path);
        Assert.False(Directory.Exists(Shared));

        string text = folder.Write("a.txt", "héllo");
        string bytes = await folder.Write("b.bin", new byte[] { 1, 2 });

        Assert.Equal((folder.Path, folder.Path), (Path.GetDirectoryName(text), Path.GetDirectoryName(bytes)));
        Assert.Equal("héllo", await File.ReadAllTextAsync(text));
        Assert.Equal([1, 2], await File.ReadAllBytesAsync(bytes));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder.Path!));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(text));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(bytes));
        }

        folder.Dispose();
        folder.Dispose();

        Assert.False(File.Exists(text));
        Assert.Empty(Directory.GetDirectories(Path.Combine(Shared, "private")));
    }

    [Fact]
    public void ClearOrphans_RemovesWhatNobodyHoldsAndLeavesTheRest()
    {
        using PrivateFolder used = new(Shared);
        string kept = used.Write("a.txt", "x");
        string left = Path.Combine(Shared, "private", "left");
        Directory.CreateDirectory(left);
        File.WriteAllText(Path.Combine(left, "live"), string.Empty);
        File.WriteAllText(Path.Combine(left, "servers.json"), "secret");
        string made = Directory.CreateDirectory(Path.Combine(Shared, "private", "made")).FullName;

        PrivateFolder.ClearOrphans(Shared);
        PrivateFolder.ClearOrphans(temp.Combine("none"));

        Assert.True(File.Exists(kept));
        Assert.False(Directory.Exists(left));
        Assert.True(Directory.Exists(made));
    }

    [Fact]
    public async Task ANameGivesTheSameFolderEachTime_UnlessItIsInUse()
    {
        PrivateFolder first = new(Shared, "session");
        string path = first.Write("a.txt", "one");
        using PrivateFolder second = new(Shared, "session");
        Assert.NotEqual(path, second.Write("a.txt", "two"));
        Assert.Equal("one", await File.ReadAllTextAsync(path));
        first.Dispose();

        string left = Path.Combine(Directory.CreateDirectory(Path.GetDirectoryName(path)!).FullName, "servers.json");
        await File.WriteAllTextAsync(left, "secret");
        using PrivateFolder third = new(Shared, "session");
        Assert.Equal(path, third.Write("a.txt", "three"));
        Assert.Equal("three", await File.ReadAllTextAsync(path));
        Assert.False(File.Exists(left));
    }

    [Fact]
    public void Write_BelowALinkOfAnother_WritesNothing()
    {
        Directory.CreateDirectory(temp.Combine("other"));
        Directory.CreateSymbolicLink(Shared, temp.Combine("other"));

        Assert.Throws<PromptException>(() => new PrivateFolder(Shared).Write("a.txt", "x"));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("other")));
    }

    [Fact]
    public async Task Open_RemovesTheFilesWithTheProcessAndWhenItCannotStart()
    {
        PromptEngineStart given = new() { WorkingFolder = temp.Path, Instructions = "Be brief.", Folder = new PrivateFolder(Shared) };
        ClaudeEngine engine = new(temp.Script("claude", "cat > /dev/null"), temp.Combine("state"));
        TurnRunner runner = new();

        IPromptProcess process = runner.Open(engine, engine.CreatePersistentStart(given), given);
        string folder = given.Folder.Path!;
        Assert.Equal("Be brief.", await File.ReadAllTextAsync(Path.Combine(folder, "instructions.md")));
        await process.DisposeAsync();
        Assert.False(Directory.Exists(folder));

        ClaudeEngine missing = new(temp.Combine("missing"), temp.Combine("state"));
        ProcessStartInfo start = missing.CreatePersistentStart(given);
        Assert.Throws<PromptException>(() => runner.Open(missing, start, given));
        Assert.Empty(Directory.GetDirectories(Path.Combine(Shared, "private")));
    }

    [Fact]
    public async Task ClearOrphans_WhileAFolderLeftBehindIsTakenAgain_LeavesItToItsHolder()
    {
        string left = Path.Combine(Shared, "private", "session");
        using CancellationTokenSource ending = new();
        Task sweeping = Task.Run(() =>
        {
            while (!ending.IsCancellationRequested)
            {
                PrivateFolder.ClearOrphans(Shared);
            }
        });

        try
        {
            for (int round = 0; round < 2000; round++)
            {
                Directory.CreateDirectory(left);
                await File.WriteAllTextAsync(Path.Combine(left, "live"), string.Empty).ContinueWith(static _ => { });
                using PrivateFolder folder = new(Shared, "session");
                string path = folder.Write("servers.json", "x");
                await Task.Yield();
                Assert.True(File.Exists(path), $"The folder was removed in round {round}.");
            }
        }
        finally
        {
            await ending.CancelAsync();
            await sweeping;
        }
    }
}
