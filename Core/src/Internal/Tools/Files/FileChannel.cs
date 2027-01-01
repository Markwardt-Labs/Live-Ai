namespace Markwardt.LiveAi;

/// <summary>
/// Sends and receives lines of JSON, between the library and the program that works on files elsewhere.
/// </summary>
internal interface IFileChannel
{
    /// <summary>
    /// Sends a value as one line.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="type">How it is written.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once it is sent.</returns>
    Task Send<T>(T value, JsonTypeInfo<T> type, CancellationToken cancellation = default);

    /// <summary>
    /// Receives the next line.
    /// </summary>
    /// <typeparam name="T">The type of the value in it.</typeparam>
    /// <param name="type">How it is read.</param>
    /// <param name="limit">The most bytes it may have.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The value.</returns>
    /// <exception cref="EndOfStreamException">The other side ended before the line did.</exception>
    /// <exception cref="InvalidDataException">The line is longer than the limit.</exception>
    /// <exception cref="JsonException">The line is not such a value.</exception>
    Task<T> Receive<T>(JsonTypeInfo<T> type, int limit, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="input">What is received.</param>
/// <param name="output">What is sent.</param>
internal sealed class FileChannel(Stream input, Stream output) : IFileChannel
{
    private readonly byte[] chunk = new byte[81920];

    private ReadOnlyMemory<byte> rest;

    /// <inheritdoc />
    public async Task Send<T>(T value, JsonTypeInfo<T> type, CancellationToken cancellation = default)
    {
        byte[] line = [.. JsonSerializer.SerializeToUtf8Bytes(value, type), (byte)'\n'];
        await output.WriteAsync(line, cancellation);
        await output.FlushAsync(cancellation);
    }

    /// <inheritdoc />
    public async Task<T> Receive<T>(JsonTypeInfo<T> type, int limit, CancellationToken cancellation = default)
    {
        using MemoryStream line = new();

        while (true)
        {
            if (rest.IsEmpty)
            {
                int read = await input.ReadAsync(chunk, cancellation);
                rest = read > 0 ? chunk.AsMemory(0, read) : throw new EndOfStreamException();
            }

            int end = rest.Span.IndexOf((byte)'\n');
            line.Write(rest.Span[..(end < 0 ? rest.Length : end)]);
            rest = end < 0 ? default : rest[(end + 1)..];

            if (line.Length > limit)
            {
                throw new InvalidDataException();
            }

            if (end >= 0)
            {
                return JsonSerializer.Deserialize(line.GetBuffer().AsSpan(0, (int)line.Length), type) ?? throw new JsonException();
            }
        }
    }
}
