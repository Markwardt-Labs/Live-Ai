namespace Markwardt.LiveAi;

/// <inheritdoc cref="IPromptWork{T}" />
/// <param name="work">The work, whose answer follows the schema of the type.</param>
/// <param name="type">How the answer is read.</param>
/// <param name="isWrapped">Whether the answer is in an object with one property.</param>
internal sealed class TypedPromptWork<T>(IPromptWork work, JsonTypeInfo<T> type, bool isWrapped) : IPromptWork<T>
{
    private Task<PromptResult<T>>? result;

    /// <inheritdoc />
    public string Id => work.Id;

    /// <inheritdoc />
    public Task<PromptResult<T>> Result
    {
        get
        {
            // Asked for each time, as that is what tells a tool that waits for it to give up its place on a local server.
            Task<PromptResult> ended = work.Result;
            return LazyInitializer.EnsureInitialized(ref result, () => Read(ended));
        }
    }

    /// <inheritdoc />
    Task<PromptResult> IPromptWork.Result => work.Result;

    /// <inheritdoc />
    public IAsyncEnumerable<PromptEvent> Events(CancellationToken cancellation = default)
        => work.Events(cancellation);

    /// <inheritdoc />
    public void Cancel()
        => work.Cancel();

    private async Task<PromptResult<T>> Read(Task<PromptResult> ended)
        => (await ended).Read(type, isWrapped);
}
