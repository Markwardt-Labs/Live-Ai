namespace Markwardt.LiveAi.Tests.Integration;

public sealed class FolderExtensionsTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    private DirectoryInfo Tree()
    {
        string inner = Directory.CreateDirectory(temp.Combine("tree/a/b")).FullName;
        string file = Path.Combine(inner, "file.txt");
        File.WriteAllText(file, "x");
        File.SetAttributes(file, FileAttributes.ReadOnly);

        if (!OperatingSystem.IsWindows())
        {
            foreach (string folder in (string[])[inner, temp.Combine("tree/a"), temp.Combine("tree")])
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }
        }

        return new DirectoryInfo(temp.Combine("tree"));
    }

    [Fact]
    public void Remove_DeletesWhatIsReadOnly()
    {
        DirectoryInfo tree = Tree();

        tree.Remove();

        Assert.False(Directory.Exists(tree.FullName));
    }

    [Fact]
    public void Remove_OfAFolderThatIsNotThere_DoesNothing()
        => new DirectoryInfo(temp.Combine("nothing")).Remove();

    [Fact]
    public void Remove_LeavesWhatALinkLeadsTo()
    {
        string outside = Directory.CreateDirectory(temp.Combine("outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "theirs.txt"), "x");
        string tree = Directory.CreateDirectory(temp.Combine("linked")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(tree, "link"), outside);

        new DirectoryInfo(tree).Remove();

        Assert.False(Directory.Exists(tree));
        Assert.True(File.Exists(Path.Combine(outside, "theirs.txt")));
    }

    [Fact]
    public void Detach_MovesAReadOnlyFolderAway()
    {
        DirectoryInfo moved = Tree().Detach(temp.Combine("removed"));

        Assert.False(Directory.Exists(temp.Combine("tree")));
        Assert.True(File.Exists(Path.Combine(moved.FullName, "a/b/file.txt")));
        moved.Remove();
        Assert.False(moved.Exists && Directory.Exists(moved.FullName));
    }
}
