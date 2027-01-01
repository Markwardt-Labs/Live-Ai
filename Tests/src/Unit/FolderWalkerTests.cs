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
}
