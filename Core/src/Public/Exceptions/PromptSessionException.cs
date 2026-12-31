namespace Markwardt.LiveAi;

/// <summary>
/// An AI session could not do what was asked of it.
/// </summary>
public class PromptSessionException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptSessionException" /> class for a failure of no particular kind.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The error behind it, if any.</param>
    public PromptSessionException(string message, Exception? innerException = null)
        : this(new PromptFailure { Kind = PromptFailureKind.Unknown, Message = message }, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptSessionException" /> class.
    /// </summary>
    /// <param name="failure">What went wrong.</param>
    /// <param name="innerException">The error behind it, if any.</param>
    public PromptSessionException(PromptFailure failure, Exception? innerException = null)
        : base(failure.Message, innerException) => Failure = failure;

    /// <summary>
    /// Gets what went wrong, in a form an application can act on.
    /// </summary>
    public PromptFailure Failure { get; }
}
