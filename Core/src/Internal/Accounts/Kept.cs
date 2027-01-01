namespace Markwardt.LiveAi;

/// <summary>
/// Keeps something that is slow to ask a tool for, for a while, and asks once for all who wait for it.
/// </summary>
/// <typeparam name="T">What is kept.</typeparam>
internal interface IKept<T>
    where T : class
{
    /// <summary>
    /// Gets what is kept, or asks for it.
    /// </summary>
    /// <param name="read">Asks for it.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The value.</returns>
    Task<T> Get(Func<CancellationToken, Task<T>> read, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class Kept<T> : IKept<T>
    where T : class
{
    private readonly TimeSpan lifetime = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim reading = new(1, 1);

    private (T Value, long At)? known;

    /// <inheritdoc />
    public async Task<T> Get(Func<CancellationToken, Task<T>> read, CancellationToken cancellation = default)
    {
        await reading.WaitAsync(cancellation);

        try
        {
            if (known is { } kept && Stopwatch.GetElapsedTime(kept.At) < lifetime)
            {
                return kept.Value;
            }

            T value = await read(cancellation);
            known = (value, Stopwatch.GetTimestamp());
            return value;
        }
        finally
        {
            reading.Release();
        }
    }
}
