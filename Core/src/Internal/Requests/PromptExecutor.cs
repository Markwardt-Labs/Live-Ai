namespace Markwardt.LiveAi;

/// <summary>
/// What runs a prompt for a <see cref="IPromptRequester" />. It is not part of the public API, which is <see cref="IPromptSession.Start" />.
/// </summary>
internal interface IPromptExecutor
{
    /// <summary>
    /// Takes a prompt on, which the session shows at once, and reports what happens while the AI works. Prompts run one at a time, in the order they arrive.
    /// </summary>
    /// <param name="run">The prompt and how to run it.</param>
    /// <param name="cancellation">Ends the work in progress.</param>
    /// <returns>The events as they happen, which have to be read, and once; the sequence ends when the AI has finished.</returns>
    /// <exception cref="ArgumentException">The prompt is not allowed.</exception>
    /// <exception cref="PromptException">The prompt cannot be taken on now.</exception>
    IAsyncEnumerable<PromptEvent> Execute(PromptRun run, CancellationToken cancellation = default);
}
