namespace Markwardt.LiveAi;

/// <summary>
/// Which versions of a tool this release of the library works with. It is part of the release and is not looked up while running.
/// </summary>
internal sealed record PromptToolSupport
{
    /// <summary>
    /// Gets the lowest version that is supported.
    /// </summary>
    public required Version Lowest { get; init; }

    /// <summary>
    /// Gets the highest version this release was tested with. A newer one is used all the same.
    /// </summary>
    public required Version Tested { get; init; }

    /// <summary>
    /// Gets the versions that are known not to work.
    /// </summary>
    public IReadOnlyList<Version> Broken { get; init; } = [];

    /// <summary>
    /// Says why a version of the tool cannot be used.
    /// </summary>
    /// <param name="name">The name of the tool.</param>
    /// <param name="version">The version that was found.</param>
    /// <returns>The reason, or <see langword="null" /> when the version can be used.</returns>
    public string? Refusal(string name, Version version)
        => version < Lowest ? $"{name} {version} is not supported: version {Lowest} or newer is needed."
            : Broken.Contains(version) ? $"{name} {version} is known not to work. Install another version ({Tested} is tested)."
            : null;
}
