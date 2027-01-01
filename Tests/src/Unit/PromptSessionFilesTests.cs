namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSessionFilesTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose()
        => folder.Dispose();

    private PromptSessionFiles Files(IStoragePool? pool = null)
        => new(folder.Path, pool ?? TestStorage.Pool(null), ".session", ".temp");

    [Fact]
    public async Task TheView_StaysTheSameUntilTheWorkspaceOrItsReachChanges()
    {
        await using PromptSessionFiles files = Files();
        PromptFileView view = files.View(true);

        Assert.Same(view, files.View(true));
        PromptFileView open = files.View(false);
        Assert.NotSame(view, open);
        files.Enter(Path.GetTempPath());

        Assert.NotSame(open, files.View(false));
        Assert.Equal(new DiskStore(Path.GetTempPath(), true).Folder, files.View(false).Folder);
    }

    [Fact]
    public async Task TheView_RefusesPathsOutsideTheWorkspaceOnlyWhenItIsSandboxed()
    {
        string outside = folder.Combine("outside.txt");
        await File.WriteAllTextAsync(outside, "secret");
        string workspace = folder.Combine("workspace");
        Directory.CreateDirectory(workspace);
        await using PromptSessionFiles files = new(workspace, TestStorage.Pool(null), ".session", ".temp");

        await Assert.ThrowsAnyAsync<Exception>(() => files.View(true).Files.ReadText(outside));
        Assert.Equal("secret", await files.View(false).Files.ReadText(outside));

        using (files.Grant(folder.Path))
        {
            Assert.Equal("secret", await files.View(true).Files.ReadText(outside));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReadOnlyView_RefusesEveryChangeOfTheWorkspaceByAnyPath(bool isSandboxed)
    {
        string workspace = Directory.CreateDirectory(folder.Combine("workspace/inner")).Parent!.FullName;
        string kept = Path.Combine(workspace, "kept.txt");
        await File.WriteAllTextAsync(kept, "kept");
        Directory.CreateSymbolicLink(folder.Combine("way"), workspace);
        File.CreateSymbolicLink(Path.Combine(workspace, "link.txt"), kept);
        await using PromptSessionFiles files = new(workspace, TestStorage.Pool(folder.Combine("storage")), ".session", ".temp");
        IStore store = files.View(isSandboxed, true).Files;

        foreach (string path in (string[])["kept.txt", "inner/../kept.txt", "link.txt", kept, folder.Combine("way/kept.txt"), $"/proc/self/root{kept}", "new.txt", folder.Combine("way/new.txt"), folder.Combine("beside.txt")])
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.WriteText(path, "changed"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.Delete(path));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.CreateFolder(path));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.Move(path, ".temp/taken"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.Move("kept.txt", path));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.Copy("kept.txt", path));
        }

        await store.WriteText(".temp/mine.txt", "mine");
        await store.WriteText(".session/mine.txt", "mine");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.Move(".temp/mine.txt", "mine.txt"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.Copy(".session/mine.txt", folder.Combine("way/mine.txt")));
        await store.Copy("kept.txt", ".session/copy.txt");

        Assert.Equal("kept", await store.ReadText(".session/copy.txt"));
        Assert.Equal("kept", await File.ReadAllTextAsync(kept));
        Assert.Equal(["inner", "kept.txt", "link.txt"], Directory.EnumerateFileSystemEntries(workspace).Select(Path.GetFileName).Order());
    }

    // A command that ran while the workspace could be changed may have left them.
    [Fact]
    public async Task AReadOnlyView_DoesNotReachTheWorkspaceThroughLinksInTheTemporaryFolder()
    {
        string workspace = Directory.CreateDirectory(folder.Combine("workspace")).FullName;
        string kept = Path.Combine(workspace, "kept.txt");
        await File.WriteAllTextAsync(kept, "kept");
        await using PromptSessionFiles files = new(workspace, TestStorage.Pool(folder.Combine("storage")), ".session", ".temp");

        using (ICommandHold hold = files.BeginCommand())
        {
            Directory.CreateSymbolicLink(Path.Combine(hold.TempFolder!, "way"), workspace);
            File.CreateSymbolicLink(Path.Combine(hold.TempFolder!, "link.txt"), kept);
            using Process link = Process.Start("ln", [kept, Path.Combine(hold.TempFolder!, "hard.txt")]);
            await link.WaitForExitAsync();
        }

        IStore store = files.View(false, true).Files;
        await Assert.ThrowsAnyAsync<Exception>(() => store.WriteText(".temp/way/new.txt", "changed"));
        await Assert.ThrowsAnyAsync<Exception>(() => store.WriteText(".temp/way/kept.txt", "changed"));
        await Assert.ThrowsAnyAsync<Exception>(() => store.Delete(".temp/way/kept.txt"));
        await Assert.ThrowsAnyAsync<Exception>(() => store.WriteText(".temp/link.txt", "changed"));
        await store.WriteText(".temp/hard.txt", "changed");

        Assert.Equal("changed", await store.ReadText(".temp/hard.txt"));
        Assert.Equal("kept", await File.ReadAllTextAsync(kept));
        Assert.Single(Directory.EnumerateFileSystemEntries(workspace));
    }

    [Fact]
    public async Task Borrowing_SharesTheStorageOfTheLenderWhichOutlivesTheBorrower()
    {
        await using PromptSessionFiles lender = Files();
        PromptSessionFiles borrower = Files();
        await borrower.Borrow(lender.Share());
        await borrower.View(true).Files.WriteText(".session/note.txt", "shared");

        await borrower.DisposeAsync();

        Assert.Equal("shared", await lender.Session.ReadText("note.txt"));
    }

    [Fact]
    public async Task Borrowing_LeavesTheSettingsOfTheStorageToTheLender()
    {
        StoragePool pool = TestStorage.Pool(null);
        PromptStorageSettings before = pool.Settings;
        await using PromptSessionFiles lender = Files();
        PromptSessionFiles borrower = Files(pool);
        await borrower.Borrow(lender.Share());

        borrower.Configure(new PromptStorageSettings { FileLimit = 1 });

        Assert.Equal(before, pool.Settings);
    }
}
