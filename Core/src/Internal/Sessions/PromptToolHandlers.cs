namespace Markwardt.LiveAi;

/// <summary>
/// What the tools of a session need the session itself for.
/// </summary>
internal sealed record PromptToolHandlers
{
    /// <summary>
    /// Gets the tool the AI answers requests with.
    /// </summary>
    public required PromptTool Respond { get; init; }

    /// <summary>
    /// Gets what puts a question of the AI to the user.
    /// </summary>
    public required PromptAsker Ask { get; init; }

    /// <summary>
    /// Gets what runs a task in a helper and returns its answer, from the task, whether the helper is given the conversation so far, and the helper the AI chose, if any.
    /// </summary>
    public required Func<string, bool, PromptHelper?, CancellationToken, Task<string>> Delegate { get; init; }

    /// <summary>
    /// Gets what gives the helpers of the session as they are now, by which those the prompt was started with and that were taken out since are refused, or <see langword="null" /> to keep to all of them.
    /// </summary>
    public Func<IReadOnlyList<PromptHelper>>? Helpers { get; init; }

    /// <summary>
    /// Gets the most bytes a download may have, at the moment of the download.
    /// </summary>
    public required Func<long> FileLimit { get; init; }

    /// <summary>
    /// Gets what gives the place the prompt that runs has on its server, or <see langword="null" /> when it needs none.
    /// </summary>
    public Func<IPromptPlace?> Place { get; init; } = () => null;
}
