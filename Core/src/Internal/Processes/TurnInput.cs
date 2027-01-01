namespace Markwardt.LiveAi;

/// <summary>
/// Input that was added to running work, as an <see cref="ITurnTracker" /> follows it until the tool has recorded it. Only the tracker changes it.
/// </summary>
/// <param name="id">The identifier the library reports the input by, or <see langword="null" /> when no report is wanted.</param>
internal sealed class TurnInput(string? id)
{
    private readonly TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets the identifier the library reports the input by, or <see langword="null" /> when no report is wanted.
    /// </summary>
    public string? Id { get; } = id;

    /// <summary>
    /// Gets a value indicating whether work does not go on for the input (<see cref="PromptInput.IsDiscardable" />).
    /// </summary>
    public bool IsDiscardable { get; init; }

    /// <summary>
    /// Gets or sets what the tool calls the input when it records it, or <see langword="null" /> while that is not known.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets the task that tells whether the tool accepted the input, which it did not when the work ended first.
    /// </summary>
    public Task<bool> Answer => answer.Task;

    /// <summary>
    /// Notes the answer of the tool. Only the first one counts.
    /// </summary>
    /// <param name="isAccepted">Whether the tool accepted the input.</param>
    public void Resolve(bool isAccepted)
        => answer.TrySetResult(isAccepted);
}
