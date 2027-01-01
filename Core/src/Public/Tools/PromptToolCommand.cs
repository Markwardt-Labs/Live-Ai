namespace Markwardt.LiveAi;

/// <summary>
/// A shell command that an <see cref="IToolProcessStarter" /> is to start.
/// </summary>
public sealed record PromptToolCommand
{
    /// <summary>
    /// Gets the workspace folder of the session, as the library knows it, which tells the starter whose command it is.
    /// </summary>
    public required string WorkspaceFolder { get; init; }

    /// <summary>
    /// Gets the folder the command is asked to run in: the workspace folder, or any other folder the AI named, which the starter maps to where the command runs.
    /// </summary>
    public required string WorkingFolder { get; init; }

    /// <summary>
    /// Gets the command line, for a POSIX shell.
    /// </summary>
    public required string Command { get; init; }

    /// <summary>
    /// Gets the temporary folder of the session on this computer, which is outside the workspace (the library's own, or the one the application chose), or <see langword="null" /> when there is none. The AI is told to find it in the environment variable <c>LIVEAI_TEMP</c>, so a starter that runs commands elsewhere makes the folder available there (a mount, for example) and sets the variable to its path there; one that runs them on this computer sets it to this path.
    /// </summary>
    public string? TempFolder { get; init; }

    /// <summary>
    /// Gets the environment variables the starter is to set for the command by their names, or to remove where the value is <see langword="null" />. There are none by default, and <c>LIVEAI_TEMP</c>, which depends on where the command runs, is never among them.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Variables { get; init; } = FrozenDictionary<string, string?>.Empty;
}
