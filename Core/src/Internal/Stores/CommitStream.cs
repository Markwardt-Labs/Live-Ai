namespace Markwardt.LiveAi;

/// <summary>
/// A stream over a copy of a file's bytes that hands them back to be stored when it is flushed and when it is disposed.
/// </summary>
internal sealed class CommitStream : MemoryStream
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CommitStream" /> class.
    /// </summary>
    /// <param name="content">The bytes the stream starts with.</param>
    /// <param name="atEnd">Whether the position starts at the end of the bytes, instead of at their start.</param>
    /// <param name="commit">Stores the bytes the stream holds.</param>
    /// <param name="isWhole">Whether the bytes are stored only once they are complete: when the stream is disposed, and not at all after a write that failed or was cancelled.</param>
    public CommitStream(byte[] content, bool atEnd, Action<byte[]> commit, bool isWhole = false)
    {
        this.commit = commit;
        this.isWhole = isWhole;
        Write(content, 0, content.Length);

        if (!atEnd)
        {
            Position = 0;
        }
    }

    private readonly Action<byte[]> commit;

    private readonly bool isWhole;

    private bool failed;

    /// <inheritdoc />
    public override void Flush()
    {
        if (!isWhole)
        {
            commit(ToArray());
        }

        base.Flush();
    }

    /// <inheritdoc />
    public override Task FlushAsync(CancellationToken cancellation)
    {
        Flush();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellation)
        => WriteAsync(buffer.AsMemory(offset, count), cancellation).AsTask();

    /// <inheritdoc />
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellation = default)
    {
        try
        {
            await base.WriteAsync(buffer, cancellation);
        }
        catch
        {
            failed = true;
            throw;
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing && CanWrite && !(isWhole && failed))
        {
            commit(ToArray());
        }

        base.Dispose(disposing);
    }
}
