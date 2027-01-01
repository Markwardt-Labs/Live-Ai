namespace Markwardt.LiveAi;

/// <summary>
/// The stream the new content of a file is written through: it goes to a file beside it, which takes the place of the old one when the stream is disposed, unless a write failed or was cancelled.
/// </summary>
/// <param name="inner">The stream of the file beside it.</param>
/// <param name="commit">Puts the new file, which is closed, in the place of the old one.</param>
/// <param name="discard">Removes the new file, which is closed.</param>
internal sealed class ReplaceStream(FileStream inner, Action commit, Action discard) : Stream
{
    private bool failed;

    private bool finished;

    /// <inheritdoc />
    public override bool CanRead => false;

    /// <inheritdoc />
    public override bool CanSeek => inner.CanSeek;

    /// <inheritdoc />
    public override bool CanWrite => inner.CanWrite;

    /// <inheritdoc />
    public override long Length => inner.Length;

    /// <inheritdoc />
    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
        => throw new NotSupportedException("The stream is only for writing.");

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin)
        => inner.Seek(offset, origin);

    /// <inheritdoc />
    public override void SetLength(long value)
    {
        try
        {
            inner.SetLength(value);
        }
        catch
        {
            failed = true;
            throw;
        }
    }

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count)
        => Write(buffer.AsSpan(offset, count));

    /// <inheritdoc />
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        try
        {
            inner.Write(buffer);
        }
        catch
        {
            failed = true;
            throw;
        }
    }

    /// <inheritdoc />
    public override void WriteByte(byte value)
        => Write([value]);

    /// <inheritdoc />
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellation)
        => WriteAsync(buffer.AsMemory(offset, count), cancellation).AsTask();

    /// <inheritdoc />
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellation = default)
    {
        try
        {
            await inner.WriteAsync(buffer, cancellation);
        }
        catch
        {
            failed = true;
            throw;
        }
    }

    /// <inheritdoc />
    public override void Flush()
    {
        try
        {
            inner.Flush();
        }
        catch
        {
            failed = true;
            throw;
        }
    }

    /// <inheritdoc />
    public override async Task FlushAsync(CancellationToken cancellation)
    {
        try
        {
            await inner.FlushAsync(cancellation);
        }
        catch
        {
            failed = true;
            throw;
        }
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (!finished)
        {
            finished = true;

            try
            {
                await inner.DisposeAsync();
            }
            catch
            {
                discard();
                throw;
            }

            Finish();
        }

        await base.DisposeAsync();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing && !finished)
        {
            finished = true;

            try
            {
                inner.Dispose();
            }
            catch
            {
                discard();
                throw;
            }

            Finish();
        }

        base.Dispose(disposing);
    }

    private void Finish()
    {
        if (failed)
        {
            discard();
        }
        else
        {
            commit();
        }
    }
}
