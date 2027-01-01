namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptImageAttachmentsTests
{
    private readonly IStore storage = new MemoryStore();

    private readonly PromptImageAttachments images = new();

    private PromptAttachment Image(string name, byte[] content)
        => new() { Name = name, MediaType = "image/png", Content = content };

    private Task<IReadOnlyList<string>> Save(params PromptAttachment[] attachments)
        => images.Save(storage, ".liveai-session", attachments);

    [Fact]
    public async Task Save_WritesEachImageAndNamesItsPath()
    {
        string note = Assert.Single(await Save(Image("shot.png", FakeImageGenerator.Png), new PromptAttachment { Name = "a.txt", MediaType = "text/plain", Content = "x"u8.ToArray() }));

        Assert.Contains(".liveai-session/attachments/shot.png", note, StringComparison.Ordinal);
        Assert.Equal(FakeImageGenerator.Png, await storage.ReadBytes("attachments/shot.png"));
    }

    [Fact]
    public async Task Save_NumbersASecondImageOfANameAndKeepsOneThatIsThereAlready()
    {
        byte[] other = [.. FakeImageGenerator.Png, 4];

        await Save(Image("shot.png", FakeImageGenerator.Png));
        string second = Assert.Single(await Save(Image("shot.png", other)));
        string again = Assert.Single(await Save(Image("shot.png", FakeImageGenerator.Png)));

        Assert.Contains("attachments/shot-2.png", second, StringComparison.Ordinal);
        Assert.Contains("attachments/shot.png", again, StringComparison.Ordinal);
        Assert.Equal(FakeImageGenerator.Png, await storage.ReadBytes("attachments/shot.png"));
        Assert.Equal(other, await storage.ReadBytes("attachments/shot-2.png"));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd.png")]
    [InlineData("C:\\photos\\my cat?.jpeg", "my cat_.png")]
    [InlineData("..", "image.png")]
    public async Task Save_MakesASafeNameWithTheExtensionOfTheContent(string name, string expected)
        => Assert.Contains($"attachments/{expected},", Assert.Single(await Save(Image(name, FakeImageGenerator.Png))), StringComparison.Ordinal);

    [Fact]
    public async Task Save_SaysThatAnImageTooLargeToBeEditedCannotBe()
    {
        string note = Assert.Single(await Save(Image("big.png", [.. FakeImageGenerator.Png, .. new byte[5 * 1024 * 1024]])));

        Assert.Contains("cannot be edited", note, StringComparison.Ordinal);
        Assert.False(await storage.IsFolder("attachments"));
    }
}
