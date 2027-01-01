namespace Markwardt.LiveAi;

/// <summary>
/// What every engine says about a failure once it has told its kind.
/// </summary>
internal static class PromptFailureExtensions
{
    extension(PromptFailureKind kind)
    {
        /// <summary>
        /// Gets whether the same request may work when it is made again, or <see langword="null" /> when that is not known.
        /// </summary>
        public bool? IsRetryable => kind switch
        {
            PromptFailureKind.Unknown or PromptFailureKind.WrongState or PromptFailureKind.InvalidOutput or PromptFailureKind.Interrupted => null,
            PromptFailureKind.RateLimit or PromptFailureKind.Overloaded or PromptFailureKind.Connection => true,
            _ => false
        };

        /// <summary>
        /// Gets a value indicating whether work that is being retried for this is ended at once, since no retry helps soon.
        /// </summary>
        public bool EndsRetrying => kind is PromptFailureKind.UsageLimit or PromptFailureKind.Authentication;
    }
}
