namespace Markwardt.LiveAi;

/// <summary>
/// Writes the notes of the application into the input of a tool that has no place of its own for them, and takes them out of what the tool stored.
/// </summary>
internal interface IHostNotes
{
    /// <summary>
    /// Writes a note so that the AI, and <see cref="Strip" />, can tell it from what the user said.
    /// </summary>
    /// <param name="note">The note.</param>
    /// <returns>The text to give.</returns>
    string Format(string note);

    /// <summary>
    /// Writes a prompt with its notes in front of it.
    /// </summary>
    /// <param name="input">The prompt.</param>
    /// <returns>The text to give.</returns>
    string Format(PromptInput input);

    /// <summary>
    /// Takes the notes from the start of a stored input.
    /// </summary>
    /// <param name="text">The input.</param>
    /// <returns>What the user said, which is empty when it was only notes.</returns>
    string Strip(string text);
}

/// <inheritdoc />
internal sealed class HostNotes : IHostNotes
{
    private readonly string opening = "<system-reminder>\nNote from the host application: ";

    private readonly string closing = "\n</system-reminder>";

    /// <inheritdoc />
    public string Format(string note)
        => $"{opening}{note}{closing}";

    /// <inheritdoc />
    public string Format(PromptInput input)
        => input.Notes.Count == 0 ? input.Text : $"{string.Join("\n\n", input.Notes.Select(Format))}\n\n{input.Text}";

    /// <inheritdoc />
    public string Strip(string text)
    {
        while (text.StartsWith(opening, StringComparison.Ordinal) && text.IndexOf(closing, StringComparison.Ordinal) is > 0 and int end)
        {
            text = text[(end + closing.Length)..].TrimStart('\n');
        }

        return text;
    }
}
