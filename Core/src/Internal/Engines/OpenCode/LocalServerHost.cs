namespace Markwardt.LiveAi;

/// <summary>
/// The model servers that the library started because the application asked for it, which end with the prompter.
/// </summary>
internal interface ILocalServerHost : IDisposable
{
    /// <summary>
    /// Starts a server, unless it was started before and still runs, and waits until it answers.
    /// </summary>
    /// <param name="address">The address the server is to answer at.</param>
    /// <param name="command">The command line that starts it.</param>
    /// <param name="variables">What the application sets or removes for it.</param>
    /// <param name="answers">Tells whether it answers.</param>
    /// <param name="cancellation">Cancels the wait, which leaves the server running.</param>
    /// <returns>A task that completes when the server answers.</returns>
    /// <exception cref="PromptException">The server could not be started, ended, or did not answer in time (<see cref="PromptFailureKind.Connection" />), or the prompter was closed.</exception>
    Task Start(Uri address, string command, IReadOnlyDictionary<string, string?> variables, Func<CancellationToken, Task<bool>> answers, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="runner">Starts the processes.</param>
internal sealed class LocalServerHost(ITurnRunner runner) : ILocalServerHost
{
    private readonly object gate = new();

    private readonly Dictionary<Uri, (Process Process, Task<string> Errors)> started = [];

    private bool isDisposed;

    /// <summary>
    /// Gets how long a server may take until it answers, in which some load their model.
    /// </summary>
    internal TimeSpan Limit { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets how often a server that starts is asked.
    /// </summary>
    internal TimeSpan Interval { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <inheritdoc />
    public async Task Start(Uri address, string command, IReadOnlyDictionary<string, string?> variables, Func<CancellationToken, Task<bool>> answers, CancellationToken cancellation = default)
    {
        (Process process, Task<string> errors) = Launch(address, command, variables);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(Limit);

        try
        {
            while (!await answers(limit.Token))
            {
                if (process.IsGone)
                {
                    string reason = await errors.ReadEnding();
                    throw Failed(address, reason.Length > 0 ? $"it ended: {reason}" : "it ended");
                }

                await Task.Delay(Interval, limit.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw Failed(address, $"it did not answer within {Limit.TotalMinutes:0.#} minutes");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            isDisposed = true;

            foreach ((Process process, _) in started.Values)
            {
                process.End();
            }

            started.Clear();
        }
    }

    private (Process Process, Task<string> Errors) Launch(Uri address, string command, IReadOnlyDictionary<string, string?> variables)
    {
        lock (gate)
        {
            if (isDisposed)
            {
                throw new PromptException(PromptFailureKind.Disposed, "The prompter was closed.");
            }

            if (started.TryGetValue(address, out (Process Process, Task<string> Errors) running) && !running.Process.IsGone)
            {
                return running;
            }

            ProcessStartInfo start = new(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh") { WorkingDirectory = Path.GetTempPath() };

            if (OperatingSystem.IsWindows())
            {
                start.Arguments = $"/d /s /c \"{command}\"";
            }
            else
            {
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add(command);
            }

            start.Give(variables);
            Process process = runner.Start("The model server", start);
            process.CloseInput();
            _ = process.StandardOutput.ReadTail();
            return started[address] = (process, process.StandardError.ReadTail());
        }
    }

    private PromptException Failed(Uri address, string reason)
        => new(PromptFailureKind.Connection, $"The model server at {address} could not be started: {reason}.");
}
