namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptImageToolTests
{
    private readonly IStore store = new MemoryStore();

    private async Task<PromptToolResult> Run(string json)
        => await new ImageTools().CreateView(store).Handler(new PromptToolCall { Arguments = JsonElement.Parse(json) }, CancellationToken.None);

    private byte[] Picture(string type)
        => type switch
        {
            "image/png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            "image/jpeg" => [0xFF, 0xD8, 0xFF, 0xE0],
            "image/gif" => [.. "GIF89a"u8],
            _ => [.. "RIFF\0\0\0\0WEBPVP8 "u8]
        };

    [Theory]
    [InlineData("docs/shot.PNG", "image/png")]
    [InlineData("a.jpg", "image/jpeg")]
    [InlineData("a.jpeg", "image/jpeg")]
    [InlineData("a.gif", "image/gif")]
    [InlineData("a.webp", "image/webp")]
    public async Task Run_ReturnsTheImageOfTheStoreByItsPath(string path, string type)
    {
        await store.WriteBytes(path, Picture(type));

        PromptToolResult result = await Run($$"""{"path":"{{path}}"}""");

        PromptAttachment image = Assert.Single(result.Files);
        Assert.Equal((Path.GetFileName(path), type), (image.Name, image.MediaType));
        Assert.Equal(Picture(type), image.Content.ToArray());
        Assert.Contains(path, result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_CleansThePathTheWayTheFileToolsDo()
    {
        await store.WriteBytes("docs/a.png", Picture("image/png"));

        PromptToolResult result = await Run("""{"path":"docs\\./x/../a.png"}""");

        Assert.Contains("docs/a.png", result.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"path":""}""", "Give the path")]
    [InlineData("""{}""", "Give the path")]
    [InlineData("""{"path":"notes.txt"}""", "Only PNG")]
    public async Task Run_RefusesWhatItCannotShow(string json, string reason)
    {
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(json));

        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_PassesOnAFileThatIsMissingAndRefusesAnImageThatIsTooLarge()
    {
        await store.WriteBytes("big.png", new byte[5 * 1024 * 1024 + 1]);

        await Assert.ThrowsAnyAsync<IOException>(() => Run("""{"path":"missing.png"}"""));
        IOException large = await Assert.ThrowsAsync<IOException>(() => Run("""{"path":"big.png"}"""));

        Assert.Contains("larger than 5 MB", large.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_GoesByTheContentAndNotByTheName()
    {
        await store.WriteBytes("shot.png", Picture("image/jpeg"));
        await store.WriteText("page.png", "<html>not found</html>");

        PromptToolResult result = await Run("""{"path":"shot.png"}""");
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"path":"page.png"}"""));

        Assert.Equal("image/jpeg", Assert.Single(result.Files).MediaType);
        Assert.Contains("whatever its name says", exception.Message, StringComparison.Ordinal);
    }
}
