namespace Markwardt.LiveAi;

/// <summary>
/// What went wrong with work of an AI, in a form an application can act on.
/// </summary>
public sealed record PromptFailure
{
    /// <summary>
    /// Gets the kind of failure.
    /// </summary>
    public required PromptFailureKind Kind { get; init; }

    /// <summary>
    /// Gets what went wrong, in the words of the tool or the library.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Gets the tool's own name for the failure, or <see langword="null" /> when it gives none. It differs between providers.
    /// </summary>
    public string? Code { get; init; }

    /// <summary>
    /// Gets whether trying again soon can help, or <see langword="null" /> when that is not known.
    /// </summary>
    public bool? IsRetryable { get; init; }

    /// <summary>
    /// Gets when a usage limit resets, or <see langword="null" /> when the failure is not one or the tool does not say.
    /// </summary>
    public DateTimeOffset? ResetsAt { get; init; }
}
