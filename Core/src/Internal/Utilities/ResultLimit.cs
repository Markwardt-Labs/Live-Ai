namespace Markwardt.LiveAi;

/// <summary>
/// How long the result of a tool may be. The library alone cuts results, the same for every provider, so each tool is given limits of its own above this one.
/// </summary>
internal sealed class ResultLimit
{
    /// <summary>
    /// Gets the most characters of a result that reach the AI, not counting the line saying what was left out.
    /// </summary>
    public int Characters { get; } = 250_000;

    /// <summary>
    /// Gets a limit in characters that no result of the library reaches, for a tool that counts those.
    /// </summary>
    public int ToolCharacters { get; } = 500_000;

    /// <summary>
    /// Gets a limit in bytes, tokens or lines that no result of the library reaches, for a tool that counts those.
    /// </summary>
    public int ToolUnits { get; } = 2_000_000;

    /// <summary>
    /// Cuts a result that is too long, keeping its start and its end.
    /// </summary>
    /// <param name="text">The result.</param>
    /// <returns>The result, with a line in place of its middle when it was cut.</returns>
    public string Cut(string text)
    {
        if (text.Length <= Characters)
        {
            return text;
        }

        int end = Characters / 4;
        int start = Characters - end;
        return $"{text[..start]}\n[... {text.Length - Characters} characters left out ...]\n{text[^end..]}";
    }
}
