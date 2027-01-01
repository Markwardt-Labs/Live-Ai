namespace Markwardt.LiveAi;

/// <summary>
/// The outcome of <see cref="IPrompter.Test" />.
/// </summary>
public sealed record PromptTestResult
{
    /// <summary>
    /// Gets a value indicating whether the tool answered a prompt, so that it is installed, signed in (or given a working key) and reachable: there is no <see cref="Failure" />.
    /// </summary>
    public bool IsAvailable => Failure is null;

    /// <summary>
    /// Gets why the tool is not available, or <see langword="null" /> when it is. Its kind tells a missing tool (<see cref="PromptFailureKind.ToolMissing" />) from a missing sign in (<see cref="PromptFailureKind.Authentication" />), and its code is <c>invalid_setup</c> for a setup that cannot be run.
    /// </summary>
    public PromptFailure? Failure { get; init; }

    /// <summary>
    /// Gets why the tool is not available, as text, or <see langword="null" /> when it is.
    /// </summary>
    public string? Error => Failure?.Message;

    /// <summary>
    /// Gets how much of the subscription is used, as the tool reports it (a list of windows, such as the current session and the week), or <see langword="null" /> when the tool does not say or it could not be read (an API key has no subscription). It is only read when the tool is available.
    /// </summary>
    public IReadOnlyList<PromptWindow>? Windows { get; init; }

    /// <summary>
    /// Gets the version of the tool that was found, or <see langword="null" /> when it could not be told.
    /// </summary>
    public Version? Version { get; init; }

    /// <summary>
    /// Gets the lowest version of the tool this release of the library supports. An older one is not available.
    /// </summary>
    public Version? LowestVersion { get; init; }

    /// <summary>
    /// Gets the highest version of the tool this release of the library was tested with. A newer one is used all the same, so this is only information.
    /// </summary>
    public Version? TestedVersion { get; init; }
}
