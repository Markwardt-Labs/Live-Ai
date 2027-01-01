namespace Markwardt.LiveAi;

/// <summary>
/// A shell command that was started.
/// </summary>
internal interface IShellCommand : IDisposable
{
    /// <summary>
    /// Gets the process that ends when the command does.
    /// </summary>
    Process Process { get; }

    /// <summary>
    /// Gets everything the command started, or <see langword="null" /> when it was started by the application, which alone knows where it runs.
    /// </summary>
    IProcessGroup? Group { get; }

    /// <summary>
    /// Ends the command and everything it started.
    /// </summary>
    void Stop();
}

/// <inheritdoc />
/// <param name="process">The process.</param>
/// <param name="group">Everything the command started, or <see langword="null" /> when that is not known.</param>
internal sealed class ShellCommand(Process process, IProcessGroup? group = null) : IShellCommand
{
    /// <inheritdoc />
    public Process Process => process;

    /// <inheritdoc />
    public IProcessGroup? Group => group;

    /// <inheritdoc />
    public void Stop()
    {
        try
        {
            process.Kill(true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
        }

        // What lost its parent is not found from the process.
        group?.End();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        process.Dispose();
        group?.Settle();
    }
}
