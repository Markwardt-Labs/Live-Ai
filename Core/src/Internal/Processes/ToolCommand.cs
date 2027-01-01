namespace Markwardt.LiveAi;

/// <summary>
/// The program that a command names, as it is started.
/// </summary>
internal sealed record ToolCommand
{
    /// <summary>
    /// Gets the full path of the program.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the arguments that come before the ones of the caller, such as the script an interpreter runs.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];
}
