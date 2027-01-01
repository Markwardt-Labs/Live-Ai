namespace Markwardt.LiveAi.Tests.Unit;

public sealed class FileOperationsTests
{
    private readonly FileOperations operations = new();

    private readonly MemoryStore store = new();

    [Fact]
    public async Task Find_Search_AndCopy_TakePathsAsTheAiWritesThem()
    {
        await store.WriteText("src/deep/a.cs", "one\ntwo\n");

        Assert.Equal("src/deep/a.cs", await operations.Find(store, "*.cs", ".\\src\\"));
        Assert.Equal("src/deep/a.cs:2:two", await operations.Search(store, "TWO", "src/x/..", "*.cs", true));
        Assert.Equal("Copied src/deep to copy/deep.", await operations.Copy(store, "src//deep/", ".\\copy\\deep"));
        Assert.Equal("one\ntwo\n", await store.ReadText("copy/deep/a.cs"));
    }

    [Fact]
    public async Task Find_StopsAtTheLimit()
    {
        for (int number = 0; number <= 1000; number++)
        {
            await store.WriteText($"{number}.txt", string.Empty);
        }

        string found = await operations.Find(store, "*.txt");

        Assert.Equal(1001, found.Split('\n').Length);
        Assert.EndsWith("(stopped at 1000 files)", found);
    }

    [Fact]
    public async Task Copy_LeavesTheContentToTheStore()
    {
        Mock<IStore> elsewhere = new(MockBehavior.Strict);
        elsewhere.Setup(mock => mock.Copy("a", "b", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        Assert.Equal("Copied a to b.", await operations.Copy(elsewhere.Object, "a", "b"));
    }
}
