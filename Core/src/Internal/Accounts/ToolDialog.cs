namespace Markwardt.LiveAi;

/// <summary>
/// A tool that is asked things one after the other, outside of any conversation. Disposing it ends the tool.
/// </summary>
internal interface IToolDialog : IAsyncDisposable
{
    /// <summary>
    /// Asks the tool something and waits for the answer.
    /// </summary>
    /// <param name="method">What to ask.</param>
    /// <param name="parameters">What goes with it.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="PromptException">The tool refused, or stopped.</exception>
    Task<JsonElement> Request(string method, JsonObject? parameters = null, CancellationToken cancellation = default);

    /// <summary>
    /// Waits for the next thing the tool says by itself.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>What it said, or <see langword="null" /> once it has stopped.</returns>
    Task<JsonElement?> Next(CancellationToken cancellation = default);
}

/// <summary>
/// What every <see cref="IToolDialog" /> shares: a tool is asked within a limit, and told that nothing more comes before it is ended.
/// </summary>
internal static class ToolDialogExtensions
{
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan grace = TimeSpan.FromSeconds(3);

    extension(IToolDialog dialog)
    {
        /// <summary>
        /// Asks the tool something it answers by itself, without a person.
        /// </summary>
        /// <param name="name">The name of the tool, used in messages.</param>
        /// <param name="method">What to ask.</param>
        /// <param name="parameters">What goes with it.</param>
        /// <param name="cancellation">Cancels the wait.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">The tool refused, stopped or did not answer in time.</exception>
        public async Task<JsonElement> Ask(string name, string method, JsonObject? parameters = null, CancellationToken cancellation = default)
        {
            try
            {
                return await dialog.Request(method, parameters, cancellation).WaitAsync(patience, cancellation);
            }
            catch (TimeoutException exception)
            {
                throw new PromptException($"{name} did not answer in time.", exception);
            }
        }
    }

    extension(Process process)
    {
        /// <summary>
        /// Lets the tool end by itself, as it may still be storing a sign-in, and ends it otherwise.
        /// </summary>
        /// <returns>A task that completes once it has ended.</returns>
        public async Task Finish()
        {
            process.CloseInput();
            using CancellationTokenSource limit = new(grace);

            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(true);
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
                {
                }
            }
            finally
            {
                process.Dispose();
            }
        }
    }
}
