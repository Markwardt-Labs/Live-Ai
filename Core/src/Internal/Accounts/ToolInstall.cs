namespace Markwardt.LiveAi;

/// <summary>
/// How the maker of a tool has it installed: a script that is downloaded and run, or a program that is there already.
/// </summary>
internal sealed record ToolInstall
{
    /// <summary>
    /// Gets the address of the script, or <see langword="null" /> for none.
    /// </summary>
    public Uri? Script { get; init; }

    /// <summary>
    /// Gets the program that is run.
    /// </summary>
    public required string Program { get; init; }

    /// <summary>
    /// Gets the arguments that come before the script.
    /// </summary>
    public IReadOnlyList<string> Before { get; init; } = [];

    /// <summary>
    /// Gets the arguments that come after it.
    /// </summary>
    public IReadOnlyList<string> After { get; init; } = [];

    /// <summary>
    /// Gets the variables it is run with.
    /// </summary>
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();
}
