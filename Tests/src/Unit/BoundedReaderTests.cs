namespace Markwardt.LiveAi.Tests.Unit;

public sealed class BoundedReaderTests
{
    private readonly BoundedReader reader = new();

    private readonly MemoryStore store = new();

    [Theory]
    [InlineData(0, 10, 0, false)]
    [InlineData(10, 10, 10, false)]
    [InlineData(11, 10, 11, true)]
    [InlineData(300000, 200000, 200001, true)]
    [InlineData(200000, 200000, 200000, false)]
    public async Task Read_StopsOneByteAfterTheLimit(int size, int limit, int expected, bool over)
    {
        byte[] content = [.. Enumerable.Range(0, size).Select(index => (byte)index)];
        using MemoryStream source = new(content);

        (ReadOnlyMemory<byte> read, bool isOver) = await reader.Read(source.ReadAsync, limit);

        Assert.Equal(over, isOver);
        Assert.Equal(content[..expected], read.ToArray());
        Assert.Equal(expected, source.Position);
    }

    [Fact]
    public async Task Read_TakesWhatASourceGivesInPieces()
    {
        Queue<byte> left = new([1, 2, 3]);

        (ReadOnlyMemory<byte> read, bool isOver) = await reader.Read((chunk, _) =>
        {
            if (!left.TryDequeue(out byte next))
            {
                return ValueTask.FromResult(0);
            }

            chunk.Span[0] = next;
            return ValueTask.FromResult(1);
        }, 5);

        Assert.False(isOver);
        Assert.Equal([1, 2, 3], read.ToArray());
    }

    [Fact]
    public async Task ReadBytes_OfAFileOverTheLimit_NamesItsKindAndItsPath()
    {
        await store.WriteBytes("big.png", new byte[(1024 * 1024) + 1]);

        IOException exception = await Assert.ThrowsAsync<IOException>(() => reader.ReadBytes(store, "big.png", 1024 * 1024, "image"));

        Assert.Equal("The image 'big.png' is larger than 1 MB.", exception.Message);
    }

    [Fact]
    public async Task ReadText_FollowsTheByteOrderMark()
    {
        await store.WriteBytes("wide.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("h\u00e9")]);
        await store.WriteText("plain.txt", "h\u00e9");

        Assert.Equal("h\u00e9", await reader.ReadText(store, "wide.txt"));
        Assert.Equal("h\u00e9", await reader.ReadText(store, "plain.txt"));
    }

    [Theory]
    [InlineData(9 * 1024 * 1024, 100, 8192)]
    [InlineData(9 * 1024 * 1024, 100000, 200000)]
    [InlineData((10 * 1024 * 1024) + 1, -1, 0)]
    public async Task TryReadText_LeavesABinaryOrTooLargeFileWithoutReadingTheRest(int size, int zeroAt, int mostRead)
    {
        byte[] content = [.. Enumerable.Repeat((byte)'a', size)];

        if (zeroAt >= 0)
        {
            content[zeroAt] = 0;
        }

        using MemoryStream source = new(content);

        Assert.Null(await reader.TryReadText(Opening(source, true), "file"));
        Assert.InRange(source.Position, 0, mostRead);
    }

    [Fact]
    public async Task TryReadText_OfAStreamThatDoesNotTellItsLength_StopsAtTheLimit()
    {
        using MemoryStream source = new([.. Enumerable.Repeat((byte)'a', 11 * 1024 * 1024)]);

        Assert.Null(await reader.TryReadText(Opening(source, false), "file"));
        Assert.Equal((10 * 1024 * 1024) + 1, source.Position);
    }

    public static TheoryData<byte[]> Contents => new()
    {
        Array.Empty<byte>(),
        "short"u8.ToArray(),
        Encoding.UTF8.GetBytes(new string('a', 8191) + "\u00e9 over the edge of the first block"),
        Enumerable.Repeat((byte)'b', 8192).ToArray(),
        (byte[])[.. Encoding.UTF8.GetPreamble(), .. "marked"u8],
        (byte[])[.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(new string('c', 9000))],
        (byte[])[.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes("d")],
        (byte[])[.. Encoding.UTF32.GetPreamble(), .. Encoding.UTF32.GetBytes(new string('e', 5000))],
        (byte[])[0xFE, 0xFF, 0x00],
        (byte[])[0xC3, 0x28, 0xFF],
        (byte[])[.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("f\0")],
        (byte[])[.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(new string('g', 9000) + "\0")],
        (byte[])[.. Enumerable.Repeat((byte)'h', 100000), 0]
    };

    [Theory]
    [MemberData(nameof(Contents))]
    public async Task TryReadText_GivesWhatReadTextDoesUnlessItIsBinary(byte[] content)
    {
        await store.WriteBytes("file", content);
        string text = await reader.ReadText(store, "file");

        Assert.Equal(text.Contains('\0') ? null : text, await reader.TryReadText(store, "file"));
    }

    private IStore Opening(MemoryStream source, bool tellsLength)
    {
        Mock<Stream> stream = new();
        stream.Setup(mock => mock.CanSeek).Returns(tellsLength);
        stream.Setup(mock => mock.Length).Returns(source.Length);
        stream.Setup(mock => mock.ReadAsync(It.IsAny<Memory<byte>>(), It.IsAny<CancellationToken>())).Returns((Memory<byte> chunk, CancellationToken cancellation) => source.ReadAsync(chunk, cancellation));
        Mock<IStore> opening = new();
        opening.Setup(mock => mock.Open("file", StoreOpenMode.Read, It.IsAny<CancellationToken>())).ReturnsAsync(stream.Object);
        return opening.Object;
    }
}
