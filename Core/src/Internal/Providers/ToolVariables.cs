namespace Markwardt.LiveAi;

/// <summary>
/// The environment variables a tool is not to take over from the application, so that a key or address reaches it only from the setup, the <see cref="PromptEnvironment" /> or the tool's own sign in and settings.
/// </summary>
internal interface IToolVariables
{
    /// <summary>
    /// Gets the names of the variables.
    /// </summary>
    IReadOnlyList<string> Names { get; }

    /// <summary>
    /// Gets a text that is the same for two of one tool exactly when they give it the same variables.
    /// </summary>
    string Key { get; }

    /// <summary>
    /// Gives the environment a process is started with what the application sets or removes, and takes the variables out. This goes ahead of whatever the library sets itself.
    /// </summary>
    /// <param name="start">The process.</param>
    void Remove(ProcessStartInfo start);
}

/// <inheritdoc />
/// <param name="names">The names of the variables.</param>
internal class ToolVariables(params IReadOnlyList<string> names) : IToolVariables
{
    /// <summary>
    /// Gets what the application sets for the tools or, where the value is <see langword="null" />, removes.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Given { get; init; } = FrozenDictionary<string, string?>.Empty;

    /// <inheritdoc />
    public string Key => string.Join('\0', Given.OrderBy(variable => variable.Key, StringComparer.Ordinal).Select(variable => variable.Value is { } value ? $"{variable.Key}={value}" : variable.Key));

    /// <inheritdoc />
    public IReadOnlyList<string> Names => names;

    /// <inheritdoc />
    public void Remove(ProcessStartInfo start)
    {
        start.Give(Given);

        foreach (string name in names)
        {
            start.Environment.Remove(name);
        }
    }
}
