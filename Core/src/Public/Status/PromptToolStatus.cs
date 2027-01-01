namespace Markwardt.LiveAi;

/// <summary>
/// Whether a tool is ready for sessions, as far as can be told without a prompt (<see cref="IPrompter.GetStatus" />).
/// </summary>
public sealed record PromptToolStatus
{
    /// <summary>
    /// Gets a value indicating whether the command of the environment can be started. One that is not may still be on the machine (<see cref="IPromptTools.Find" />).
    /// </summary>
    public required bool IsInstalled { get; init; }

    /// <summary>
    /// Gets the full path of the program, or <see langword="null" /> when it is not installed.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// Gets the version of the tool, or <see langword="null" /> when it could not be told.
    /// </summary>
    public Version? Version { get; init; }

    /// <summary>
    /// Gets the lowest version this release of the library supports.
    /// </summary>
    public Version? LowestVersion { get; init; }

    /// <summary>
    /// Gets the highest version this release of the library was tested with. A newer one is used all the same.
    /// </summary>
    public Version? TestedVersion { get; init; }

    /// <summary>
    /// Gets a value indicating whether the tool has a sign-in or is given an API key, neither of which is tried, or <see langword="null" /> when it needs none (local models) or it could not be told.
    /// </summary>
    public bool? IsSignedIn { get; init; }

    /// <summary>
    /// Gets the account that is signed in, or <see langword="null" /> for none and for an API key.
    /// </summary>
    public PromptAccount? Account { get; init; }

    /// <summary>
    /// Gets why the tool cannot be used or its sign-in could not be told, or <see langword="null" />. A missing sign-in is not a failure.
    /// </summary>
    public PromptFailure? Failure { get; init; }
}
