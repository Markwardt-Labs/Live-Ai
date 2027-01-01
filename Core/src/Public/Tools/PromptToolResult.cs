namespace Markwardt.LiveAi;

/// <summary>
/// What a <see cref="PromptTool" /> gives the AI. A string converts to a result of that text.
/// </summary>
public sealed record PromptToolResult
{
    /// <summary>
    /// Makes a result of a text.
    /// </summary>
    /// <param name="text">The text.</param>
    public static implicit operator PromptToolResult(string text)
        => new() { Text = text };

    /// <summary>
    /// Gets the text.
    /// </summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>
    /// Gets the files that go with the text: images (PNG, JPEG, GIF and WebP, at most 5 MB each), which the AI is shown, and text files, which are put into the text with their names. The limits for the files of a prompt hold for them together, and anything else fails the call.
    /// </summary>
    public IReadOnlyList<PromptAttachment> Files { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the call failed, which the AI is told together with the text. An exception of the handler does the same with its message.
    /// </summary>
    public bool IsError { get; init; }
}
