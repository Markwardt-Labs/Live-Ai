namespace Markwardt.LiveAi;

/// <summary>
/// Gathers what is streamed of the message the AI is writing, for work that ends before the message is complete.
/// </summary>
internal interface IPromptDraft
{
    /// <summary>
    /// Gets what was streamed of the open message, or <see langword="null" /> when there is none or it is blank.
    /// </summary>
    string? Text { get; }

    /// <summary>
    /// Takes in what happened: a piece of the message is added to it, a complete message ends it, and after a retry or a change of the model the message is written again from its beginning.
    /// </summary>
    /// <param name="happened">What happened.</param>
    void Take(PromptEvent happened);

    /// <summary>
    /// Ends the message, which came complete.
    /// </summary>
    void Complete();
}

/// <inheritdoc />
internal sealed class PromptDraft : IPromptDraft
{
    private readonly StringBuilder text = new();

    // The text of a try that failed stays until the next one writes something, as that may never happen.
    private bool isStale;

    /// <inheritdoc />
    public string? Text => text.ToString() is { } written && !string.IsNullOrWhiteSpace(written) ? written : null;

    /// <inheritdoc />
    public void Take(PromptEvent happened)
    {
        if (happened is PromptRetryEvent or PromptModelChangedEvent)
        {
            isStale = true;
        }
        else if (happened is PromptMessageEvent)
        {
            Complete();
        }
        else if (happened is PromptDeltaEvent or PromptThinkingEvent or PromptToolCallEvent && isStale)
        {
            Complete();
        }

        if (happened is PromptDeltaEvent piece)
        {
            text.Append(piece.Text);
        }
    }

    /// <inheritdoc />
    public void Complete()
    {
        text.Clear();
        isStale = false;
    }
}
