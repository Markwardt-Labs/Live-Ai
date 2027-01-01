namespace Markwardt.LiveAi;

/// <summary>
/// Asks the one question of a temporary session.
/// </summary>
internal static class PromptAsking
{
    extension(IPromptSession session)
    {
        /// <summary>
        /// Asks a question and waits for what comes of it.
        /// </summary>
        /// <param name="prompt">The prompt.</param>
        /// <param name="options">What goes along with it, or <see langword="null" /> for nothing.</param>
        /// <param name="cancellation">Ends the work, which is told as such.</param>
        /// <returns>The result, which tells of a failure of the work.</returns>
        /// <exception cref="ArgumentException">The prompt or an option is not allowed.</exception>
        /// <exception cref="PromptException">The prompt cannot be taken on.</exception>
        public async Task<PromptResult> Ask(string prompt, PromptRequestOptions? options, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            IPromptWork work = session.Start(prompt, (options ?? new()) with { Mode = PromptRequestMode.Direct });
            using CancellationTokenRegistration leaving = cancellation.Register(work.Cancel);
            PromptResult result = await work.Result;

            if (result.End == PromptEnd.Interrupted)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            return result;
        }
    }
}
