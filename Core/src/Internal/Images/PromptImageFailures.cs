namespace Markwardt.LiveAi;

/// <summary>
/// Tells the failures of an image service apart, whichever it is.
/// </summary>
internal static class PromptImageFailures
{
    extension(HttpResponseMessage response)
    {
        /// <summary>
        /// Makes the exception for an answer that is an error.
        /// </summary>
        /// <param name="message">What the service said.</param>
        /// <param name="code">The service's own name for the error, or <see langword="null" /> for none.</param>
        /// <returns>The exception.</returns>
        public PromptException Refusal(string message, string? code = null)
        {
            PromptFailureKind kind = ((int)response.StatusCode, code) switch
            {
                (_, "insufficient_quota" or "billing_hard_limit_reached") => PromptFailureKind.UsageLimit,
                (_, "moderation_blocked" or "content_policy_violation") => PromptFailureKind.Refused,
                (401 or 403, _) => PromptFailureKind.Authentication,
                (429, _) => PromptFailureKind.RateLimit,
                (503 or 529, _) => PromptFailureKind.Overloaded,
                (502 or 504, _) => PromptFailureKind.Connection,
                (400 or 404 or 413 or 422, _) => PromptFailureKind.InvalidRequest,
                _ => PromptFailureKind.Unknown
            };

            // A model that is gone is a matter of the setup, which the application can put right.
            return code == "model_not_found" ? new PromptException(PromptFailureKind.Configuration, message, "missing_model") : new PromptException(kind, message, code);
        }
    }

    extension(Exception exception)
    {
        /// <summary>
        /// Makes the exception for a service that could not be asked or whose answer could not be read.
        /// </summary>
        /// <param name="message">What went wrong.</param>
        /// <returns>The exception, which is a broken connection unless the service did answer.</returns>
        public PromptException Unanswered(string message)
            => new(exception is HttpRequestException or TaskCanceledException ? PromptFailureKind.Connection : PromptFailureKind.Unknown, message, null, null, exception);
    }
}
