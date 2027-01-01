namespace Markwardt.LiveAi;

/// <summary>
/// A line that a search found.
/// </summary>
/// <param name="Path">The path of the file.</param>
/// <param name="Line">The number of the line, starting at 1.</param>
/// <param name="Text">The line, shortened when it is long.</param>
internal sealed record FileMatch(string Path, int Line, string Text);
