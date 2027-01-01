namespace Markwardt.LiveAi;

/// <summary>
/// A process of a tool together with the folder of the files it was started with, which is removed when the process has ended.
/// </summary>
/// <param name="process">The process.</param>
/// <param name="folder">The folder.</param>
internal sealed class FolderProcess(IPromptProcess process, IPrivateFolder folder) : IPromptProcess
{
    /// <inheritdoc />
    public bool IsRunning => process.IsRunning;

    /// <inheritdoc />
    public bool HasDied => process.HasDied;

    /// <inheritdoc />
    public string? Conversation => process.Conversation;

    /// <inheritdoc />
    public IAsyncEnumerable<PromptEngineEvent> Run(PromptInput input, CancellationToken cancellation = default)
        => process.Run(input, cancellation);

    /// <inheritdoc />
    public Task<bool> Steer(PromptInput input, CancellationToken cancellation = default)
        => process.Steer(input, cancellation);

    /// <inheritdoc />
    public IAsyncEnumerable<PromptEngineEvent> Compact(CancellationToken cancellation = default)
        => process.Compact(cancellation);

    /// <inheritdoc />
    public Task<PromptContext> GetContext(CancellationToken cancellation = default)
        => process.GetContext(cancellation);

    /// <inheritdoc />
    public Task<bool> Interrupt(CancellationToken cancellation = default)
        => process.Interrupt(cancellation);

    /// <inheritdoc />
    public void Stop()
        => process.Stop();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            await process.DisposeAsync();
        }
        finally
        {
            folder.Dispose();
        }
    }
}
