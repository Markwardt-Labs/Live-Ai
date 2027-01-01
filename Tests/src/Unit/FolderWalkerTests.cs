namespace Markwardt.LiveAi.Tests.Unit;

public sealed class FolderWalkerTests
{
    private readonly Mock<IStore> store = new();

    private readonly FolderWalker walker = new();

    private void Holds(string folder, params StoreEntry[] entries)
        => store.Setup(mock => mock.List(folder, false, It.IsAny<CancellationToken>())).Returns(entries.ToAsyncEnumerable());

    [Fact]
    public async Task Walk_GivesFilesByNameAndThenThoseOfTheFoldersWithoutGitAndLinks()
    {
        Holds(string.Empty, new("z.txt", false), new("b", true), new(".git", true), new("a", true), new("link", true) { IsLink = true }, new("c.txt", false));
        Holds("a", new StoreEntry("in.txt", false), new StoreEntry("deep", true));
        Holds("a/deep", new StoreEntry("x.txt", false));
        Holds("b", new StoreEntry("in.txt", false) { IsLink = true });

        Assert.Equal(["c.txt", "z.txt", "a/in.txt", "a/deep/x.txt", "b/in.txt"], await walker.Walk(store.Object, string.Empty).ToListAsync());
    }

    [Fact]
    public async Task Walk_PassesOverAFolderItCannotReadButNotAMissingStart()
    {
        Holds("top", new StoreEntry("closed", true), new StoreEntry("open", true));
        Holds("top/open", new StoreEntry("x.txt", false));
        store.Setup(mock => mock.List("top/closed", false, It.IsAny<CancellationToken>())).Throws(new UnauthorizedAccessException());
        store.Setup(mock => mock.List("missing", false, It.IsAny<CancellationToken>())).Throws(new DirectoryNotFoundException());

        Assert.Equal(["top/open/x.txt"], await walker.Walk(store.Object, "top").ToListAsync());
        await Assert.ThrowsAsync<DirectoryNotFoundException>(async () => await walker.Walk(store.Object, "missing").ToListAsync());
    }

    [Fact]
    public async Task Walk_LeavesOutWhatItIsTold_InTheOrderThatWalkOrderCompares()
    {
        MemoryStore files = new();

        foreach (string path in new[] { "top/z.txt", "top/a/b.txt", "top/a/c/d.txt", "top/a.txt", "top/a-b/e.txt", "top/out/f.txt", "top/g/out/h.txt" })
        {
            await files.WriteText(path, string.Empty);
        }

        List<string> walked = await new FolderWalker().Walk(files, "top", ["top/out"]).ToListAsync();

        Assert.Equal(["top/a.txt", "top/z.txt", "top/a/b.txt", "top/a/c/d.txt", "top/a-b/e.txt", "top/g/out/h.txt"], walked);
        Assert.Equal(walked, walked.AsEnumerable().Reverse().Order(new WalkOrder()));
    }

    [Fact]
    public async Task Walk_LeavesOutWhatTheGitignoreFilesSay_OnlyWhenAskedTo()
    {
        MemoryStore files = await Files((".gitignore", "*.log\nbuild/\n"), ("a.log", ""), ("a.txt", ""), ("build/x.txt", ""), ("src/.gitignore", "!keep.log\n/local\n"), ("src/keep.log", ""), ("src/b.log", ""), ("src/local", ""), ("src/deep/local", ""));

        Assert.Equal([".gitignore", "a.txt", "src/.gitignore", "src/keep.log", "src/deep/local"], await new FolderWalker().Walk(files, string.Empty, null, true).ToListAsync());
        Assert.Equal(9, (await new FolderWalker().Walk(files, string.Empty).ToListAsync()).Count);
    }

    [Theory]
    [InlineData("src", "src/a.txt")]
    [InlineData("build", "build/b.txt,build/deep/c.txt")]
    [InlineData("build/deep", "build/deep/c.txt")]
    public async Task Walk_FollowsTheRulesAboveTheStart_UnlessTheStartIsLeftOutItself(string start, string expected)
    {
        MemoryStore files = await Files((".gitignore", "build/\n*.txt\n!a.txt\n"), ("src/a.txt", ""), ("src/x.txt", ""), ("build/b.txt", ""), ("build/deep/c.txt", ""));

        Assert.Equal(expected.Split(','), await new FolderWalker().Walk(files, start, null, true).ToListAsync());
    }

    [Fact]
    public async Task Walk_KeepsTheRulesOfARepositoryOutOfAnotherInIt()
    {
        MemoryStore files = await Files((".gitignore", "*.txt\n"), ("a.txt", ""), ("other/.git/HEAD", ""), ("other/.gitignore", "no.md\n"), ("other/b.txt", ""), ("other/no.md", ""), ("other/deep/c.txt", ""));

        Assert.Equal([".gitignore", "other/.gitignore", "other/b.txt", "other/deep/c.txt"], await new FolderWalker().Walk(files, string.Empty, null, true).ToListAsync());
        Assert.Equal(["other/deep/c.txt"], await new FolderWalker().Walk(files, "other/deep", null, true).ToListAsync());
    }

    [Fact]
    public async Task Walk_DoesNotLetRulesReachIntoAMountedFolder()
    {
        MemoryStore files = await Files((".gitignore", ".*\n!.gitignore\n*.txt\n"), ("a.txt", ""));
        MemoryStore mounted = await Files(("b.txt", ""), ("c/.gitignore", "d.txt\n"), ("c/d.txt", ""), ("c/e.txt", ""));
        MountedStore store = new(files, new Dictionary<string, IStore> { [".liveai-temp"] = mounted });

        Assert.Equal([".gitignore", ".liveai-temp/b.txt", ".liveai-temp/c/.gitignore", ".liveai-temp/c/e.txt"], await new FolderWalker().Walk(store, string.Empty, null, true).ToListAsync());
        Assert.Equal([".liveai-temp/c/.gitignore", ".liveai-temp/c/e.txt"], await new FolderWalker().Walk(store, ".liveai-temp/c", null, true).ToListAsync());
    }

    private async Task<MemoryStore> Files(params (string Path, string Content)[] files)
    {
        MemoryStore made = new();

        foreach ((string path, string content) in files)
        {
            await made.WriteText(path, content);
        }

        return made;
    }
}
