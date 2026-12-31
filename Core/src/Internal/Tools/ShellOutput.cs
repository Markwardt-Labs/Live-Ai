namespace Markwardt.LiveAi;

/// <summary>
/// The output of a shell command as it is written: its start and its latest lines, with the middle left out once it is too long to keep.
/// </summary>
/// <param name="headLimit">The most characters kept from the start.</param>
/// <param name="tailLimit">The most characters kept from the end, which rolls on as lines arrive.</param>
/// <param name="lineLimit">The most characters kept of one line, whose middle is left out beyond that.</param>
internal sealed class ShellOutput(int headLimit = 16 * 1024, int tailLimit = 48 * 1024, int lineLimit = 8 * 1024)
{
    private readonly List<string> head = [];

    private readonly Queue<string> tail = new();

    private readonly List<ShellLine> writing = [];

    private readonly object gate = new();

    private int headLength;

    private int tailLength;

    private bool isHeadFull;

    private long omittedLines;

    private long omittedCharacters;

    /// <summary>
    /// Gets a value indicating whether lines were left out because the output is too long.
    /// </summary>
    public bool IsCut
    {
        get
        {
            lock (gate)
            {
                return omittedLines > 0;
            }
        }
    }

    private string Omission => $"[... {omittedLines} lines ({omittedCharacters} characters) left out ...]";

    /// <summary>
    /// Starts a line that a stream is written into, which is part of the output also before it ends.
    /// </summary>
    /// <returns>The line.</returns>
    public ShellLine Begin()
    {
        ShellLine line = new(lineLimit);

        lock (gate)
        {
            writing.Add(line);
        }

        return line;
    }

    /// <summary>
    /// Adds what a stream wrote. A line feed ends a line, and a carriage return without one starts the line over, as for a progress bar, so that only its last state is kept.
    /// </summary>
    /// <param name="line">The line of the stream, from <see cref="Begin" />.</param>
    /// <param name="text">What was written.</param>
    public void Write(ShellLine line, ReadOnlySpan<char> text)
    {
        lock (gate)
        {
            while (!text.IsEmpty)
            {
                int at = text.IndexOfAny('\r', '\n');
                line.Append(at < 0 ? text : text[..at]);

                if (at < 0)
                {
                    return;
                }

                if (text[at] == '\n')
                {
                    Keep(line.Take());
                }
                else
                {
                    line.Return();
                }

                text = text[(at + 1)..];
            }
        }
    }

    /// <summary>
    /// Ends the line of a stream that has ended.
    /// </summary>
    /// <param name="line">The line of the stream.</param>
    public void End(ShellLine line)
    {
        lock (gate)
        {
            if (writing.Remove(line) && !line.IsEmpty)
            {
                Keep(line.Take());
            }
        }
    }

    /// <summary>
    /// Adds a whole line of output.
    /// </summary>
    /// <param name="text">The line.</param>
    public void Add(string text)
    {
        ShellLine line = new(lineLimit);
        line.Append(text);

        lock (gate)
        {
            Keep(line.Take());
        }
    }

    /// <summary>
    /// Gets the last lines of the output.
    /// </summary>
    /// <param name="count">The most lines to return.</param>
    /// <returns>The lines joined by line breaks, without a trailing one. When lines were left out and more are asked for than the end holds, a line saying so comes first.</returns>
    public string Tail(int count)
    {
        lock (gate)
        {
            List<string> latest = [.. omittedLines > 0 ? tail : head.Concat(tail), .. Unfinished()];
            IEnumerable<string> shown = latest.Skip(Math.Max(0, latest.Count - count));
            return string.Join('\n', omittedLines > 0 && count > latest.Count ? shown.Prepend(Omission) : shown);
        }
    }

    /// <inheritdoc />
    public override string ToString()
    {
        lock (gate)
        {
            return string.Concat(head.Concat(omittedLines > 0 ? [Omission] : []).Concat(tail).Concat(Unfinished()).Select(line => line + Environment.NewLine));
        }
    }

    private IEnumerable<string> Unfinished()
        => writing.Where(line => !line.IsEmpty).Select(line => line.ToString());

    private void Keep(string line)
    {
        if (!isHeadFull && headLength + line.Length + 1 <= headLimit)
        {
            head.Add(line);
            headLength += line.Length + 1;
            return;
        }

        isHeadFull = true;
        tail.Enqueue(line);
        tailLength += line.Length + 1;

        while (tailLength > tailLimit && tail.Count > 1)
        {
            string dropped = tail.Dequeue();
            tailLength -= dropped.Length + 1;
            omittedLines++;
            omittedCharacters += dropped.Length + 1;
        }
    }
}
