namespace Markwardt.LiveAi;

/// <summary>
/// The line a stream of a command is writing: the start and the end of it, up to a limit.
/// </summary>
/// <param name="limit">The most characters of the line that are kept.</param>
internal sealed class ShellLine(int limit)
{
    private readonly StringBuilder start = new();

    private readonly StringBuilder end = new();

    private readonly int endLimit = limit / 4;

    private long omitted;

    private bool isReturned;

    /// <summary>
    /// Gets a value indicating whether nothing is in the line.
    /// </summary>
    public bool IsEmpty => start.Length == 0 && end.Length == 0;

    /// <summary>
    /// Adds text to the line, which replaces what it held when the line was started over.
    /// </summary>
    /// <param name="text">The text, without line breaks.</param>
    public void Append(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return;
        }

        if (isReturned)
        {
            Clear();
        }

        int room = Math.Min(text.Length, limit - endLimit - start.Length);
        start.Append(text[..room]);
        end.Append(text[room..]);

        if (end.Length > endLimit * 2)
        {
            omitted += end.Length - endLimit;
            end.Remove(0, end.Length - endLimit);
        }
    }

    /// <summary>
    /// Starts the line over with the next text, and keeps what it holds until then.
    /// </summary>
    public void Return()
        => isReturned = true;

    /// <summary>
    /// Gets the line and starts a new one.
    /// </summary>
    /// <returns>The line.</returns>
    public string Take()
    {
        string line = ToString();
        Clear();
        return line;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        int excess = Math.Max(0, end.Length - endLimit);
        long left = omitted + excess;
        return left == 0 ? $"{start}{end}" : $"{start}[... {left} characters left out ...]{end.ToString(excess, end.Length - excess)}";
    }

    private void Clear()
    {
        start.Clear();
        end.Clear();
        omitted = 0;
        isReturned = false;
    }
}
