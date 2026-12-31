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
    /// Takes the variables out of the environment a process is started with. This goes ahead of whatever the library sets itself.
    /// </summary>
    /// <param name="start">The process.</param>
    void Remove(ProcessStartInfo start);
}

/// <inheritdoc />
/// <param name="names">The names of the variables.</param>
internal class ToolVariables(params IReadOnlyList<string> names) : IToolVariables
{
    /// <inheritdoc />
    public IReadOnlyList<string> Names => names;

    /// <inheritdoc />
    public void Remove(ProcessStartInfo start)
    {
        foreach (string name in names)
        {
            start.Environment.Remove(name);
        }
    }
}
