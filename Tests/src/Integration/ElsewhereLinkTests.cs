namespace Markwardt.LiveAi.Tests.Integration;

public sealed class ElsewhereLinkTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly Mock<IFileProgram> there = new();

    public void Dispose()
        => temp.Dispose();

    [Theory]
    [InlineData("workspace/link", "")]
    [InlineData("alias/link", "")]
    [InlineData("alias/link", "/")]
    public async Task Delete_OfALinkToAFolder_RemovesTheLinkOnly(string path, string end)
    {
        Directory.CreateDirectory(temp.Combine("workspace/precious"));
        await File.WriteAllTextAsync(temp.Combine("workspace/precious/kept.txt"), "kept");
        Directory.CreateSymbolicLink(temp.Combine("workspace/link"), temp.Combine("workspace/precious"));
        Directory.CreateSymbolicLink(temp.Combine("alias"), temp.Combine("workspace"));
        ElsewhereStore store = new(new DiskStore(temp.Combine("workspace")), () => there.Object);

        await store.Delete(temp.Combine(path) + end);

        Assert.False(Path.Exists(temp.Combine("workspace/link")));
        Assert.Equal("kept", await File.ReadAllTextAsync(temp.Combine("workspace/precious/kept.txt")));
        there.VerifyNoOtherCalls();
    }
}
