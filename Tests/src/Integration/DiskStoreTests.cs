namespace Markwardt.LiveAi.Tests.Integration;

public sealed class DiskStoreTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly TempFolder outside = new();

    private readonly DiskStore disk;

    public DiskStoreTests()
        => disk = new DiskStore(temp.Path);

    public void Dispose()
    {
        temp.Dispose();
        outside.Dispose();
    }

    [Theory]
    [InlineData(".git/config")]
    [InlineData("nested/.git/hooks/pre-commit")]
    [InlineData(".GIT/config")]
    [InlineData(".git. /config")]
    [InlineData("git~1/config")]
    [InlineData(".git::$INDEX_ALLOCATION/config")]
    [InlineData(".g\u200cit/config")]
    [InlineData(".git")]
    public async Task ASandboxRefusesToChangeAGitFolder(string path)
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.WriteText(path, "[core]", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.CreateFolder(path, CancellationToken.None));
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public async Task ASandboxReadsAGitFolderButLeavesItAsItIs()
    {
        Directory.CreateDirectory(temp.Combine(".git"));
        File.WriteAllText(temp.Combine(".git/config"), "config");
        File.WriteAllText(temp.Combine("file.txt"), "file");

        Assert.Equal("config", await disk.ReadText(".git/config", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Delete(".git", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Move(".git/config", "taken", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Move(".git", "taken", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Move("file.txt", ".git/file.txt", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Copy("file.txt", ".git/file.txt", CancellationToken.None));
        Assert.Equal(["config"], Directory.EnumerateFileSystemEntries(temp.Combine(".git")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task ASandboxRefusesToChangeAGitFolderThroughALink()
    {
        Directory.CreateDirectory(temp.Combine(".git"));
        Directory.CreateSymbolicLink(temp.Combine("link"), temp.Combine(".git"));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.WriteText("link/config", "[core]", CancellationToken.None));
    }

    [Fact]
    public async Task WithoutASandboxAGitFolderIsAsWritableAsAnyOther()
    {
        await new DiskStore(temp.Path, false).WriteText(".git/config", "config", CancellationToken.None);

        Assert.Equal("config", File.ReadAllText(temp.Combine(".git/config")));
    }

    [Fact]
    public async Task ALinkThroughAnotherLinkOutOfTheFolderIsRefused()
    {
        File.WriteAllText(outside.Combine("secret.txt"), "secret");
        Directory.CreateSymbolicLink(temp.Combine("b"), outside.Path);
        File.CreateSymbolicLink(temp.Combine("a"), temp.Combine("b/secret.txt"));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.ReadText("a", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.WriteText("a", "changed", CancellationToken.None));
        Assert.Equal("secret", File.ReadAllText(outside.Combine("secret.txt")));
    }

    [Fact]
    public async Task Write_CreatesFoldersAndRead_ReturnsTheText()
    {
        await disk.WriteText("a/b/file.txt", "héllo\nworld", CancellationToken.None);

        Assert.Equal("héllo\nworld", await disk.ReadText("a/b/file.txt", CancellationToken.None));
        Assert.Equal("héllo\nworld", await File.ReadAllTextAsync(temp.Combine("a/b/file.txt")));
    }

    [Fact]
    public async Task Write_ReplacesTheContent()
    {
        await disk.WriteText("file.txt", "long long long", CancellationToken.None);
        await disk.WriteText("file.txt", "short", CancellationToken.None);

        Assert.Equal("short", await disk.ReadText("file.txt", CancellationToken.None));
    }

    [Fact]
    public async Task List_ReturnsFilesAndFolders()
    {
        await disk.WriteText("one.txt", "1", CancellationToken.None);
        await disk.WriteText("sub/two.txt", "2", CancellationToken.None);

        List<StoreEntry> entries = await disk.List(string.Empty).ToListAsync();

        Assert.Equal([new StoreEntry("one.txt", false), new StoreEntry("sub", true)], entries.OrderBy(entry => entry.Path));
        Assert.Equal([new StoreEntry("two.txt", false)], await disk.List("sub").ToListAsync());
    }

    [Fact]
    public async Task Read_WhenMissing_SaysSo()
    {
        FileNotFoundException exception = await Assert.ThrowsAsync<FileNotFoundException>(() => disk.ReadText("nope.txt", CancellationToken.None));
        DirectoryNotFoundException folder = await Assert.ThrowsAsync<DirectoryNotFoundException>(() => disk.List("nope").ToListAsync().AsTask());

        Assert.Equal("The file 'nope.txt' does not exist.", exception.Message);
        Assert.Equal("The folder 'nope' does not exist.", folder.Message);
    }

    [Fact]
    public async Task Write_OverAFolder_Throws()
    {
        Directory.CreateDirectory(temp.Combine("folder"));

        await Assert.ThrowsAsync<IOException>(() => disk.WriteText("folder", "x", CancellationToken.None));
    }

    [Fact]
    public async Task Delete_DeletesFilesAndFoldersAlsoWhenTheyAreNotEmpty()
    {
        await disk.WriteText("dir/file.txt", "x", CancellationToken.None);
        await disk.WriteText("tree/deep/more/file.txt", "x", CancellationToken.None);
        Directory.CreateDirectory(temp.Combine("empty"));

        await disk.Delete("dir/file.txt", CancellationToken.None);
        await disk.Delete("dir", CancellationToken.None);
        await disk.Delete("empty", CancellationToken.None);
        await disk.Delete("tree", CancellationToken.None);

        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
        await Assert.ThrowsAsync<FileNotFoundException>(() => disk.Delete("gone", CancellationToken.None));
    }

    [Fact]
    public async Task Delete_And_Move_RefuseTheWorkspaceItself()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Delete(string.Empty, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Move(string.Empty, "elsewhere", CancellationToken.None));
        Assert.True(Directory.Exists(temp.Path));
    }

    [Fact]
    public async Task Move_MovesFilesAndFoldersAndNeverReplaces()
    {
        await disk.WriteText("a.txt", "A", CancellationToken.None);
        await disk.WriteText("dir/inner.txt", "I", CancellationToken.None);
        await disk.WriteText("taken.txt", "T", CancellationToken.None);

        await disk.Move("a.txt", "new/b.txt", CancellationToken.None);
        await disk.Move("dir", "moved", CancellationToken.None);

        Assert.Equal("A", await disk.ReadText("new/b.txt", CancellationToken.None));
        Assert.Equal("I", await disk.ReadText("moved/inner.txt", CancellationToken.None));
        await Assert.ThrowsAsync<IOException>(() => disk.Move("new/b.txt", "taken.txt", CancellationToken.None));
        await Assert.ThrowsAsync<FileNotFoundException>(() => disk.Move("missing", "x", CancellationToken.None));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("a/../../outside.txt")]
    public async Task Paths_ThatLeadOutside_AreRefused(string path)
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.ReadText(path, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.WriteText(path, "x", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.List(path).ToListAsync().AsTask());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Delete(path, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Move("x", path, CancellationToken.None));
    }

    [Fact]
    public async Task Paths_ThroughALinkThatLeadsOutside_AreRefused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await File.WriteAllTextAsync(outside.Combine("secret.txt"), "secret");
        Directory.CreateSymbolicLink(temp.Combine("link"), outside.Path);
        File.CreateSymbolicLink(temp.Combine("file-link.txt"), outside.Combine("secret.txt"));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.ReadText("link/secret.txt", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.ReadText("file-link.txt", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.WriteText("link/new.txt", "x", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.List("link").ToListAsync().AsTask());
        Assert.False(File.Exists(outside.Combine("new.txt")));
    }

    [Fact]
    public async Task Paths_ThroughALinkThatStaysInside_Work()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await disk.WriteText("real/file.txt", "inside", CancellationToken.None);
        Directory.CreateSymbolicLink(temp.Combine("alias"), temp.Combine("real"));

        Assert.Equal("inside", await disk.ReadText("alias/file.txt", CancellationToken.None));
    }

    [Fact]
    public async Task Root_ThatIsItselfALink_IsUsedAsItsTarget()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string link = outside.Combine("workspace-link");
        Directory.CreateSymbolicLink(link, temp.Path);
        DiskStore viaLink = new(link);

        await viaLink.WriteText("file.txt", "x", CancellationToken.None);

        Assert.Equal("x", await File.ReadAllTextAsync(temp.Combine("file.txt")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => viaLink.ReadText("../x", CancellationToken.None));
    }

    [Fact]
    public async Task Copy_CopiesAFolderTreeOnDisk()
    {
        await disk.WriteText("src/a.txt", "A", CancellationToken.None);
        await disk.WriteText("src/deep/b.txt", "B", CancellationToken.None);

        await disk.Copy("src", "copy");

        Assert.Equal("A", await File.ReadAllTextAsync(temp.Combine("copy/a.txt")));
        Assert.Equal("B", await File.ReadAllTextAsync(temp.Combine("copy/deep/b.txt")));
        await Assert.ThrowsAsync<IOException>(() => disk.Copy("src", "copy"));
        await Assert.ThrowsAsync<FileNotFoundException>(() => disk.Copy("none", "elsewhere"));
    }

    [Fact]
    public async Task Copy_NeverLeavesTheStore()
    {
        await disk.WriteText("a.txt", "A", CancellationToken.None);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Copy("a.txt", "../a-copy.txt"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Copy("../outside.txt", "b.txt"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.IsFolder("../outside"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.GetSize("../outside"));
    }

    [Fact]
    public void Open_RevealsTheFullPathOfTheFolder()
    {
        DiskStore relative = DiskStore.Open(Path.GetRelativePath(Directory.GetCurrentDirectory(), temp.Path));

        Assert.Equal(temp.Path, DiskStore.Open(temp.Path).Folder);
        Assert.Equal(temp.Path, relative.Folder);
    }

    [Fact]
    public async Task Open_MakesAConfinedStoreOfAFolderOnDisk()
    {
        IStore files = DiskStore.Open(temp.Path);

        await files.WriteText("a/b.txt", "text");

        Assert.Equal("text", await File.ReadAllTextAsync(temp.Combine("a/b.txt")));
        Assert.Equal("text", await files.ReadText("a/b.txt"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => files.ReadText("../outside.txt"));
    }

    [Fact]
    public void FromDisk_AcceptsARelativePathAndRefusesAFolderThatDoesNotExist()
    {
        DirectoryNotFoundException exception = Assert.Throws<DirectoryNotFoundException>(() => DiskStore.Open(temp.Combine("missing")));

        Assert.Contains("does not exist", exception.Message);
        Assert.NotNull(DiskStore.Open(Path.GetRelativePath(Directory.GetCurrentDirectory(), temp.Path)));
    }

    [Fact]
    public async Task Write_And_Read_AreByteForByteForAnyContent()
    {
        byte[] bytes = [0, 255, 10, 13, 0xEF, 0xBB, 0xBF, 128, 0, 1];
        using MemoryStream source = new(bytes);

        await disk.WriteFrom("bin/data.dat", source);

        Assert.Equal(bytes, await File.ReadAllBytesAsync(temp.Combine("bin/data.dat")));
        await using Stream read = await disk.Open("bin/data.dat", StoreOpenMode.Read);
        using MemoryStream copy = new();
        await read.CopyToAsync(copy);
        Assert.Equal(bytes, copy.ToArray());
    }

    [Fact]
    public async Task Write_ReadsTheStreamFromWhereItIsAndLeavesItOpen()
    {
        using MemoryStream source = new([1, 2, 3, 4, 5]);
        source.Position = 2;

        await disk.WriteFrom("tail.dat", source);

        Assert.Equal([3, 4, 5], await File.ReadAllBytesAsync(temp.Combine("tail.dat")));
        Assert.True(source.CanRead);
        Assert.Equal(5, source.Position);
    }

    [Fact]
    public async Task Write_ReplacesLongerContentCompletely()
    {
        await disk.WriteText("a.txt", "a very long first version");
        using MemoryStream source = new([65]);

        await disk.WriteFrom("a.txt", source);

        Assert.Equal("A", await File.ReadAllTextAsync(temp.Combine("a.txt")));
    }

    [Fact]
    public async Task Write_OfAStreamThatFails_Throws()
        => await Assert.ThrowsAsync<InvalidOperationException>(() => disk.WriteFrom("x.dat", new FailingStream()));

    [Fact]
    public async Task Replace_KeepsTheModeAndFollowsALinkToTheFile()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await disk.WriteText("real/run.sh", "one");
        File.SetUnixFileMode(temp.Combine("real/run.sh"), (UnixFileMode)0x1E8);
        File.CreateSymbolicLink(temp.Combine("link.sh"), temp.Combine("real/run.sh"));

        await disk.WriteText("link.sh", "two");

        Assert.Equal("two", await File.ReadAllTextAsync(temp.Combine("real/run.sh")));
        Assert.Equal((UnixFileMode)0x1E8, File.GetUnixFileMode(temp.Combine("real/run.sh")));
        Assert.NotNull(new FileInfo(temp.Combine("link.sh")).LinkTarget);
        Assert.Equal(["run.sh"], Directory.EnumerateFileSystemEntries(temp.Combine("real")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Replace_InAFolderThatTakesNoNewFile_WritesInPlace()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await disk.WriteText("closed/a.txt", "a long first version");
        File.SetUnixFileMode(temp.Combine("closed"), UnixFileMode.UserRead | UnixFileMode.UserExecute);

        try
        {
            await disk.WriteText("closed/a.txt", "short");
            Assert.Equal("short", await disk.ReadText("closed/a.txt"));
        }
        finally
        {
            File.SetUnixFileMode(temp.Combine("closed"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task Replace_OfAReadOnlyFile_IsRefused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await disk.WriteText("a.txt", "kept");
        File.SetUnixFileMode(temp.Combine("a.txt"), UnixFileMode.UserRead);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.WriteText("a.txt", "x"));

        Assert.Equal("kept", await disk.ReadText("a.txt"));
    }

    [Fact]
    public async Task Replace_RemovesWhatACrashLeftAndNothingElse()
    {
        string old = $".liveai-{Guid.NewGuid():N}.tmp";
        string recent = $".liveai-{Guid.NewGuid():N}.tmp";

        foreach (string name in new[] { old, recent, ".liveai-notes.tmp" })
        {
            File.WriteAllText(temp.Combine(name), "x");
        }

        File.SetLastWriteTimeUtc(temp.Combine(old), DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(temp.Combine(".liveai-notes.tmp"), DateTime.UtcNow.AddDays(-2));

        await disk.WriteText("a.txt", "x");

        Assert.Equal(new[] { recent, ".liveai-notes.tmp", "a.txt" }.Order(StringComparer.Ordinal), Directory.EnumerateFiles(temp.Path).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal));
        Assert.Equal([".liveai-notes.tmp", "a.txt"], (await disk.List(string.Empty).ToListAsync()).Select(entry => entry.Path).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(StoreOpenMode.Read)]
    [InlineData(StoreOpenMode.Open)]
    [InlineData(StoreOpenMode.Replace)]
    [InlineData(StoreOpenMode.Append)]
    public async Task ANamedPipe_IsRefusedInsteadOfWaitedFor(StoreOpenMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await Pipe("pipe");

        IOException exception = await Assert.ThrowsAsync<IOException>(() => Task.Run(() => disk.Open("pipe", mode)).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.StartsWith("'pipe' is not a regular file", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFolderWithANamedPipe_IsNotCopiedAndLeavesNothing()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await disk.WriteText("src/a.txt", "x");
        await Pipe("src/pipe");

        await Assert.ThrowsAsync<IOException>(() => Task.Run(() => disk.Copy("src", "copy")).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal([temp.Combine("src")], Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Theory]
    [InlineData("src")]
    [InlineData("src/a.txt")]
    public async Task Copy_ThatIsCancelled_LeavesNothing(string from)
    {
        await disk.WriteText("src/a.txt", "x");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => disk.Copy(from, "copy", new CancellationToken(true)));

        Assert.Equal([temp.Combine("src")], Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public async Task Copy_KeepsTheModeAndTheTimeOfAFile()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await disk.WriteText("a.sh", "x");
        File.SetUnixFileMode(temp.Combine("a.sh"), (UnixFileMode)0x1FD);
        DateTime time = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(temp.Combine("a.sh"), time);

        await disk.Copy("a.sh", "b.sh");

        Assert.Equal((UnixFileMode)0x1FD, File.GetUnixFileMode(temp.Combine("b.sh")));
        Assert.Equal(time, File.GetLastWriteTimeUtc(temp.Combine("b.sh")));
    }

    [Theory]
    [InlineData("small.txt")]
    [InlineData("many")]
    public async Task Copy_WhereTheTargetAppearsMeanwhile_LeavesTheTarget(string from)
    {
        await disk.WriteText("small.txt", "mine");
        await disk.WriteText("many/a.txt", "mine");
        int copied = 0;

        for (int round = 0; round < 100; round++)
        {
            string to = $"to-{round}";
            using Barrier start = new(2);
            Task<bool> other = Task.Run(() =>
            {
                start.SignalAndWait();

                try
                {
                    using FileStream made = new(temp.Combine(to), FileMode.CreateNew);
                    made.Write("theirs"u8);
                    return true;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            });
            start.SignalAndWait();

            try
            {
                await disk.Copy(from, to);
                copied++;
            }
            catch (IOException)
            {
            }

            if (await other)
            {
                Assert.Equal("theirs", File.ReadAllText(temp.Combine(to)));
            }
        }

        Assert.InRange(copied, 0, 100);
    }

    [Fact]
    public async Task Delete_ThatIsCancelled_Stops_AndNeverEntersALink()
    {
        await disk.WriteText("tree/deep/a.txt", "x");
        File.WriteAllText(outside.Combine("kept.txt"), "kept");
        Directory.CreateSymbolicLink(temp.Combine("tree/out"), outside.Path);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => disk.Delete("tree", new CancellationToken(true))));
        Assert.True(File.Exists(temp.Combine("tree/deep/a.txt")));
        await disk.Delete("tree");

        Assert.False(Directory.Exists(temp.Combine("tree")));
        Assert.True(File.Exists(outside.Combine("kept.txt")));
    }

    [Fact]
    public async Task ALinkSwappedInWhileAPathIsOpened_NeverLeadsOut()
    {
        Directory.CreateDirectory(temp.Combine("inside"));
        File.WriteAllText(temp.Combine("inside/a.txt"), "inside");
        File.WriteAllText(outside.Combine("a.txt"), "secret");
        Directory.CreateSymbolicLink(temp.Combine("out"), outside.Path);
        Directory.CreateDirectory(temp.Combine("place"));
        File.WriteAllText(temp.Combine("place/a.txt"), "inside");
        using CancellationTokenSource stop = new();
        Task swapping = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                Directory.Move(temp.Combine("place"), temp.Combine("aside"));
                Directory.Move(temp.Combine("out"), temp.Combine("place"));
                Directory.Move(temp.Combine("place"), temp.Combine("out"));
                Directory.Move(temp.Combine("aside"), temp.Combine("place"));
            }
        });
        int read = 0;

        for (int round = 0; round < 20000; round++)
        {
            try
            {
                Assert.Equal("inside", await disk.ReadText("place/a.txt"));
                read++;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        await stop.CancelAsync();
        await swapping;
        Assert.True(read > 0);
    }

    private async Task Pipe(string name)
    {
        using Process make = Process.Start("mkfifo", [temp.Combine(name)]);
        await make.WaitForExitAsync();
        Assert.Equal(0, make.ExitCode);
    }

    [Fact]
    public async Task Read_OfALargeFile_StreamsItWithoutALimit()
    {
        await using (FileStream big = File.Create(temp.Combine("big.dat")))
        {
            big.SetLength((20L * 1024 * 1024) + 1);
        }

        await using Stream read = await disk.Open("big.dat", StoreOpenMode.Read);

        Assert.Equal((20L * 1024 * 1024) + 1, read.Length);
        byte[] first = new byte[4];
        Assert.Equal(4, await read.ReadAsync(first));
    }

    [Fact]
    public async Task Read_StreamIsReleasedWhenDisposed()
    {
        await disk.WriteText("a.txt", "A");

        await using (Stream read = await disk.Open("a.txt", StoreOpenMode.Read))
        {
            Assert.True(read.CanRead);
        }

        await disk.WriteText("a.txt", "B");
        Assert.Equal("B", await File.ReadAllTextAsync(temp.Combine("a.txt")));
    }

    [Fact]
    public async Task Read_OfAFolderOrAMissingFile_Throws()
    {
        Directory.CreateDirectory(temp.Combine("folder"));

        await Assert.ThrowsAsync<FileNotFoundException>(() => disk.Open("folder", StoreOpenMode.Read));
        await Assert.ThrowsAsync<FileNotFoundException>(() => disk.Open("missing", StoreOpenMode.Read));
    }

    private sealed class FailingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
            => throw new InvalidOperationException("the source failed");

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task AbsolutePaths_InsideTheFolder_AreTheSameAsTheRelativeOnesInASandbox()
    {
        await File.WriteAllTextAsync(temp.Combine("here.txt"), "inside");

        Assert.Equal("inside", await disk.ReadText(temp.Combine("here.txt"), CancellationToken.None));
        await disk.WriteText(temp.Combine("made/by-absolute.txt"), "x", CancellationToken.None);
        Assert.Equal("x", await File.ReadAllTextAsync(temp.Combine("made/by-absolute.txt")));
        Assert.Equal(["by-absolute.txt"], (await disk.List(temp.Combine("made")).ToListAsync()).Select(entry => entry.Path));
    }

    [Fact]
    public async Task AbsolutePaths_OutsideTheFolder_AreRefusedInASandbox()
    {
        await File.WriteAllTextAsync(outside.Combine("secret.txt"), "secret");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.ReadText(outside.Combine("secret.txt"), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.WriteText(outside.Combine("new.txt"), "x", CancellationToken.None));
        Assert.Throws<UnauthorizedAccessException>(() => disk.List(outside.Path));
        Assert.False(File.Exists(outside.Combine("new.txt")));
    }

    [Fact]
    public async Task WithoutASandbox_AnyPathOnTheMachineIsValidAbsoluteOrRelative()
    {
        DiskStore open = new(temp.Path, false);
        await File.WriteAllTextAsync(outside.Combine("secret.txt"), "secret");
        string relative = Path.GetRelativePath(temp.Path, outside.Combine("secret.txt"));

        Assert.Equal("secret", await open.ReadText(outside.Combine("secret.txt"), CancellationToken.None));
        Assert.Equal("secret", await open.ReadText(relative, CancellationToken.None));
        await open.WriteText(outside.Combine("made/new.txt"), "x", CancellationToken.None);
        Assert.Equal("x", await File.ReadAllTextAsync(outside.Combine("made/new.txt")));
        Assert.Contains(await open.List(outside.Path).ToListAsync(), entry => entry.Path == "secret.txt");
        Assert.True(await open.IsFolder(outside.Path));
        await open.Copy(outside.Combine("secret.txt"), "copied.txt");
        Assert.Equal("secret", await File.ReadAllTextAsync(temp.Combine("copied.txt")));
        await open.Delete(outside.Combine("made"));
        Assert.False(Directory.Exists(outside.Combine("made")));
    }

    [Fact]
    public async Task WithoutASandbox_RelativePathsStillStartAtTheFolder()
    {
        DiskStore open = new(temp.Path, false);

        await open.WriteText("note.txt", "x", CancellationToken.None);

        Assert.True(File.Exists(temp.Combine("note.txt")));
    }

    [Fact]
    public async Task TheRootOfTheMachine_CanNeitherBeDeletedMovedNorCopiedOver()
    {
        DiskStore open = new(temp.Path, false);
        string root = Path.GetPathRoot(temp.Path)!;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => open.Delete(root));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => open.Move(root, temp.Combine("moved")));
        await Assert.ThrowsAsync<ArgumentException>(() => open.Copy("x", root));
    }

    [Fact]
    public async Task FindingAndSearchingDoNotEnterLinksToFolders()
    {
        Directory.CreateDirectory(temp.Combine("real"));
        File.WriteAllText(temp.Combine("real/a.txt"), "needle");
        File.WriteAllText(outside.Combine("b.txt"), "needle");
        Directory.CreateSymbolicLink(temp.Combine("real/loop"), temp.Path);
        Directory.CreateSymbolicLink(temp.Combine("out"), outside.Path);
        IReadOnlyList<PromptTool> tools = new FileTools().Create(disk);

        string found = await tools.Single(tool => tool.Name == "find_files").Run(JsonDocument.Parse("""{"pattern":"*.txt"}""").RootElement, CancellationToken.None);
        string searched = await tools.Single(tool => tool.Name == "search_files").Run(JsonDocument.Parse("""{"pattern":"needle"}""").RootElement, CancellationToken.None);

        Assert.Equal("real/a.txt", found);
        Assert.Equal("real/a.txt:1:needle", searched);
    }

    [Fact]
    public async Task Move_OfALink_MovesTheLinkAndNotWhatItLeadsTo()
    {
        Directory.CreateDirectory(temp.Combine("real"));
        await File.WriteAllTextAsync(temp.Combine("real/file.txt"), "x");
        File.CreateSymbolicLink(temp.Combine("file-link"), temp.Combine("real/file.txt"));
        Directory.CreateSymbolicLink(temp.Combine("folder-link"), temp.Combine("real"));
        Directory.CreateSymbolicLink(temp.Combine("out-link"), outside.Path);

        await disk.Move("file-link", "moved/file");
        await disk.Move("folder-link", "moved/folder");
        await disk.Move("out-link", "moved/out");

        Assert.Equal("x", await disk.ReadText("moved/file"));
        Assert.Equal("x", await disk.ReadText("moved/folder/file.txt"));
        Assert.Equal(temp.Combine("real"), new DirectoryInfo(temp.Combine("moved/folder")).LinkTarget);
        Assert.Equal(outside.Path, new DirectoryInfo(temp.Combine("moved/out")).LinkTarget);
        Assert.Equal("x", await File.ReadAllTextAsync(temp.Combine("real/file.txt")));
        Assert.Equal(["moved", "real"], Directory.GetFileSystemEntries(temp.Path).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task Move_OfALinkToAnotherStore_TakesWhatItLeadsToAndRemovesTheLink()
    {
        await File.WriteAllTextAsync(temp.Combine("file.txt"), "x");
        File.CreateSymbolicLink(temp.Combine("link"), temp.Combine("file.txt"));
        MountedStore mounted = new(disk, new Dictionary<string, IStore> { ["other"] = new DiskStore(outside.Path) });

        await mounted.Move("link", "other/copy.txt");

        Assert.Equal("x", await File.ReadAllTextAsync(outside.Combine("copy.txt")));
        Assert.Null(new FileInfo(outside.Combine("copy.txt")).LinkTarget);
        Assert.Equal(["file.txt"], Directory.GetFileSystemEntries(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Delete_OfALink_RemovesTheLinkAndNotWhatItLeadsTo()
    {
        Directory.CreateDirectory(temp.Combine("real"));
        File.WriteAllText(temp.Combine("real/a.txt"), "kept");
        File.WriteAllText(outside.Combine("b.txt"), "kept");
        File.CreateSymbolicLink(temp.Combine("file"), temp.Combine("real/a.txt"));
        Directory.CreateSymbolicLink(temp.Combine("folder"), temp.Combine("real"));
        Directory.CreateSymbolicLink(temp.Combine("out"), outside.Path);
        File.CreateSymbolicLink(temp.Combine("lost"), temp.Combine("nowhere"));

        foreach (string link in new[] { "file", "folder/", "out", "lost" })
        {
            await disk.Delete(link);
        }

        Assert.Equal([temp.Combine("real")], Directory.EnumerateFileSystemEntries(temp.Path));
        Assert.Equal("kept", File.ReadAllText(temp.Combine("real/a.txt")));
        Assert.Equal("kept", File.ReadAllText(outside.Combine("b.txt")));
    }

    [Fact]
    public async Task Delete_OfALinkInAGitFolderOrBehindALinkOut_IsRefused()
    {
        Directory.CreateDirectory(temp.Combine(".git"));
        File.CreateSymbolicLink(temp.Combine(".git/hook"), temp.Combine("nowhere"));
        File.CreateSymbolicLink(outside.Combine("link"), outside.Combine("nowhere"));
        Directory.CreateSymbolicLink(temp.Combine("out"), outside.Path);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Delete(".git/hook"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Delete("out/link"));

        Assert.NotNull(new FileInfo(temp.Combine(".git/hook")).LinkTarget);
        Assert.NotNull(new FileInfo(outside.Combine("link")).LinkTarget);
    }

    [Fact]
    public async Task AFileOfTheTemporaryFolderWithAnotherNameOutside_IsNeverWrittenThrough()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string other = outside.Combine("b.txt");
        File.WriteAllText(other, "kept");
        string folder = Directory.CreateDirectory(temp.Combine("closed")).FullName;
        using Process linking = Process.Start("ln", [other, Path.Combine(folder, "b.txt")]);
        await linking.WaitForExitAsync();
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        try
        {
            Mock<ISessionTemp> places = new();
            places.Setup(mock => mock.Existing).Returns(temp.Path);
            places.Setup(mock => mock.Make()).Returns(temp.Path);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new SessionTempStore(places.Object).WriteText("closed/b.txt", "changed"));
            Assert.Equal("kept", File.ReadAllText(other));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task ListingAndFinding_StopWhenTheyAreCancelled()
    {
        for (int index = 0; index < 50; index++)
        {
            Directory.CreateDirectory(temp.Combine($"{index}"));
            File.WriteAllText(temp.Combine($"{index}/a.txt"), string.Empty);
        }

        using CancellationTokenSource cancel = new();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await new FileScanner().Find(disk, "*.txt", string.Empty, null, cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await disk.List(string.Empty, true, cancel.Token).ToListAsync());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await disk.GetSize(string.Empty, cancel.Token));
    }
}
