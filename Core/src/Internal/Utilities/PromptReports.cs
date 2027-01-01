namespace Markwardt.LiveAi;

/// <summary>
/// Turns the errors of the system and of closing into what the library reports.
/// </summary>
internal static class PromptReports
{
    extension(Exception exception)
    {
        /// <summary>
        /// Gives what a caller is told of an error: closing the session is not a cancel, and what the system refuses is a <see cref="PromptException" />.
        /// </summary>
        /// <param name="isClosed">Whether the session is being ended at once, which ends its work with any error.</param>
        /// <param name="cancellation">The token the caller gave.</param>
        /// <returns>The error itself when it is told as it is, as is one of the caller's own token or a wrong argument.</returns>
        public Exception Reported(bool isClosed = false, CancellationToken cancellation = default)
            => exception switch
            {
                OperationCanceledException when cancellation.IsCancellationRequested => exception,
                ObjectDisposedException => PromptException.Closed(exception),
                OperationCanceledException or IOException or PromptException { Failure.Kind: PromptFailureKind.Unknown } when isClosed => PromptException.Closed(exception),
                NotSupportedException => new PromptException(PromptFailureKind.Unsupported, exception.Message, null, null, exception),
                IOException or UnauthorizedAccessException => new PromptException(exception.Message, exception),
                _ => exception
            };
    }

    extension(Task task)
    {
        /// <summary>
        /// Waits for work and reports its errors as <see cref="Reported(Exception, bool, CancellationToken)" /> gives them.
        /// </summary>
        /// <param name="closing">Is cancelled when the session is ended at once.</param>
        /// <param name="cancellation">The token the caller gave.</param>
        /// <returns>A task that completes with the work.</returns>
        public async Task Reported(CancellationToken closing = default, CancellationToken cancellation = default)
        {
            try
            {
                await task;
            }
            catch (Exception exception) when (exception.Reported(closing.IsCancellationRequested, cancellation) is { } told && told != exception)
            {
                throw exception.Reported(closing.IsCancellationRequested, cancellation);
            }
        }
    }

    extension<TResult>(Task<TResult> task)
    {
        /// <summary>
        /// Waits for work and reports its errors as <see cref="Reported(Exception, bool, CancellationToken)" /> gives them.
        /// </summary>
        /// <param name="closing">Is cancelled when the session is ended at once.</param>
        /// <param name="cancellation">The token the caller gave.</param>
        /// <returns>The result of the work.</returns>
        public async Task<TResult> Reported(CancellationToken closing = default, CancellationToken cancellation = default)
        {
            await ((Task)task).Reported(closing, cancellation);
            return await task;
        }
    }
}
