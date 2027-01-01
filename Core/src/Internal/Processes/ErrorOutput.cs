namespace Markwardt.LiveAi;

/// <summary>
/// Reads what a process that ended wrote to its standard error.
/// </summary>
internal static class ErrorOutput
{
    private static readonly int kept = 64 * 1024;

    extension(StreamReader error)
    {
        /// <summary>
        /// Reads the standard error of a process for as long as it is open, so that the process never waits for it, and keeps only the end.
        /// </summary>
        /// <returns>The last 64 K characters, once the stream has ended.</returns>
        public async Task<string> ReadTail()
        {
            StringBuilder text = new();
            Memory<char> buffer = new char[4096];

            try
            {
                for (int read = await error.ReadAsync(buffer); read > 0; read = await error.ReadAsync(buffer))
                {
                    text.Append(buffer.Span[..read]);

                    if (text.Length > kept * 2)
                    {
                        text.Remove(0, text.Length - kept);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
            {
            }

            return text.Length > kept ? text.ToString(text.Length - kept, kept) : text.ToString();
        }
    }

    extension(Task<string> errors)
    {
        /// <summary>
        /// Waits for the rest of the standard error of a process that ended, which something the process started can hold open for as long as it runs, so the wait has a limit.
        /// </summary>
        /// <returns>The text without surrounding white space, which is empty when it did not end in time.</returns>
        public async Task<string> ReadEnding()
        {
            try
            {
                return (await errors.WaitAsync(TimeSpan.FromSeconds(5))).Trim();
            }
            catch (TimeoutException)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Makes the failure of a process that ended without saying why on its output.
        /// </summary>
        /// <param name="name">The name of the tool, used when the process wrote nothing.</param>
        /// <returns>The failure.</returns>
        public async Task<PromptFailure> ReadFailure(string name)
        {
            string detail = await errors.ReadEnding();
            return new PromptFailure { Kind = PromptFailureKind.Unknown, Message = detail.Length > 0 ? detail : $"{name} stopped." };
        }
    }
}
