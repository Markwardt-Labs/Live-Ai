namespace Markwardt.LiveAi;

/// <summary>
/// Reads content into memory up to a limit, so that nothing the AI names can fill it.
/// </summary>
internal interface IBoundedReader
{
    /// <summary>
    /// Gets the most bytes of a file that are read as text.
    /// </summary>
    int TextLimit { get; }

    /// <summary>
    /// Reads a source to its end or to a limit.
    /// </summary>
    /// <param name="source">Reads the next bytes into the memory it is given and tells how many there were, which is none at the end.</param>
    /// <param name="limit">The most bytes that are wanted.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The bytes, and whether there were more than the limit, in which case there is one byte more than it.</returns>
    Task<(ReadOnlyMemory<byte> Content, bool IsOver)> Read(Func<Memory<byte>, CancellationToken, ValueTask<int>> source, int limit, CancellationToken cancellation = default);

    /// <summary>
    /// Reads a whole file of a store.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The file.</param>
    /// <param name="limit">The most bytes it may have.</param>
    /// <param name="kind">What the file is called when it is refused, such as <c>file</c>.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The bytes of the file.</returns>
    /// <exception cref="IOException">The file is larger than the limit.</exception>
    Task<ReadOnlyMemory<byte>> ReadBytes(IStore store, string path, int limit, string kind, CancellationToken cancellation = default);

    /// <summary>
    /// Reads a whole file of a store as text, in UTF-8 or the encoding its byte order mark names.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The text of the file.</returns>
    /// <exception cref="IOException">The file is larger than <see cref="TextLimit" />.</exception>
    Task<string> ReadText(IStore store, string path, CancellationToken cancellation = default);

    /// <summary>
    /// Reads a whole file as <see cref="ReadText" /> does, if it is text of a size that is read. What it is shows in its size and its first block, so no more is read of one that is not.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The text of the file, or <see langword="null" /> when it is binary (it has a NUL character) or larger than <see cref="TextLimit" />.</returns>
    Task<string?> TryReadText(IStore store, string path, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class BoundedReader : IBoundedReader
{
    private readonly int firstBlock = 8192;

    /// <inheritdoc />
    public int TextLimit => 10 * 1024 * 1024;

    /// <inheritdoc />
    public async Task<(ReadOnlyMemory<byte> Content, bool IsOver)> Read(Func<Memory<byte>, CancellationToken, ValueTask<int>> source, int limit, CancellationToken cancellation = default)
    {
        using MemoryStream content = new();
        byte[] chunk = new byte[81920];
        int read;

        do
        {
            read = await source(chunk.AsMemory(0, (int)Math.Min(chunk.Length, limit + 1L - content.Length)), cancellation);
            content.Write(chunk, 0, read);
        }
        while (read > 0 && content.Length <= limit);

        return (content.GetBuffer().AsMemory(0, (int)content.Length), content.Length > limit);
    }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> ReadBytes(IStore store, string path, int limit, string kind, CancellationToken cancellation = default)
    {
        await using Stream stream = await store.Open(path, StoreOpenMode.Read, cancellation);
        (ReadOnlyMemory<byte> content, bool isOver) = await Read(stream.ReadAsync, limit, cancellation);
        return isOver ? throw new IOException($"The {kind} '{path}' is larger than {limit / 1024 / 1024} MB.") : content;
    }

    /// <inheritdoc />
    public async Task<string> ReadText(IStore store, string path, CancellationToken cancellation = default)
    {
        ReadOnlyMemory<byte> content = await ReadBytes(store, path, TextLimit, "file", cancellation);
        return await Decode(content, cancellation);
    }

    /// <inheritdoc />
    public async Task<string?> TryReadText(IStore store, string path, CancellationToken cancellation = default)
    {
        await using Stream stream = await store.Open(path, StoreOpenMode.Read, cancellation);

        if (stream.CanSeek && stream.Length > TextLimit)
        {
            return null;
        }

        byte[] block = new byte[firstBlock];
        int start = await stream.ReadAtLeastAsync(block, block.Length, false, cancellation);
        bool isWide = IsWide(block.AsSpan(0, start));

        // Only the first block when the text is wide, where a zero byte is part of most characters.
        if (isWide ? (await Decode(block.AsMemory(0, start), cancellation)).Contains('\0') : block.AsSpan(0, start).Contains((byte)0))
        {
            return null;
        }

        if (start < block.Length)
        {
            return await Decode(block.AsMemory(0, start), cancellation);
        }

        bool isBinary = false;
        (ReadOnlyMemory<byte> rest, bool isOver) = await Read(
            async (memory, token) =>
            {
                int read = isBinary ? 0 : await stream.ReadAsync(memory, token);
                isBinary |= !isWide && memory.Span[..read].Contains((byte)0);
                return read;
            },
            TextLimit - start,
            cancellation);

        if (isOver || isBinary)
        {
            return null;
        }

        byte[] whole = [.. block, .. rest.Span];
        string text = await Decode(whole, cancellation);
        return text.Contains('\0') ? null : text;
    }

    // UTF-16 and UTF-32 with a byte order mark, as the decoding recognises them.
    private bool IsWide(ReadOnlySpan<byte> start)
        => start is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] or [0, 0, 0xFE, 0xFF, ..];

    private async Task<string> Decode(ReadOnlyMemory<byte> content, CancellationToken cancellation = default)
    {
        using MemoryStream buffer = new(content.ToArray());
        using StreamReader text = new(buffer, Encoding.UTF8, true);
        return await text.ReadToEndAsync(cancellation);
    }
}
