namespace Markwardt.LiveAi;

/// <summary>
/// What a shell command holds while it runs: it keeps the temporary folder of the session from being swept, and tells where that folder is.
/// </summary>
internal interface ICommandHold : IDisposable
{
    /// <summary>
    /// Gets the full path of the temporary folder of the session, or <see langword="null" /> when there is none.
    /// </summary>
    string? TempFolder { get; }
}

/// <inheritdoc />
/// <param name="tempFolder">The full path of the temporary folder of the session, or <see langword="null" />.</param>
/// <param name="released">Runs once when the hold is disposed, or <see langword="null" /> for nothing.</param>
internal sealed class CommandHold(string? tempFolder = null, Action? released = null) : ICommandHold
{
    private int disposed;

    /// <inheritdoc />
    public string? TempFolder { get; } = tempFolder;

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            released?.Invoke();
        }
    }
}
