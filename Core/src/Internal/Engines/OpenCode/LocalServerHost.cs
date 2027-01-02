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
    /// <param name="limit">How long the server may take until it answers, or <see langword="null" /> for <see cref="LocalServerHost.Limit" />.</param>
    /// <param name="cancellation">Cancels the wait, which leaves the server running.</param>
    /// <returns>A task that completes when the server answers.</returns>
    /// <exception cref="PromptException">The server could not be started, ended, or did not answer in time (<see cref="PromptFailureKind.Connection" />), or the prompter was closed.</exception>
    Task Start(Uri address, string command, IReadOnlyDictionary<string, string?> variables, Func<CancellationToken, Task<bool>> answers, TimeSpan? limit = null, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="runner">Starts the processes.</param>
internal sealed class LocalServerHost(ITurnRunner runner) : ILocalServerHost
{
    private readonly object gate = new();

    private readonly Dictionary<Uri, (Process Process, Task<string> Errors, ProcessGroup Group)> started = [];

    // Every command that was run and may still have something running, also one that ended and left its server behind.
    private readonly List<(Process Process, ProcessGroup Group)> launched = [];

    private bool isDisposed;

    /// <summary>
    /// Gets how long a server may take until it answers, in which some load their model.
    /// </summary>
    internal TimeSpan Limit { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets how often a server that starts is asked.
    /// </summary>
    internal TimeSpan Interval { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Gets how long the server is still waited for once its process has ended, since another may be starting the same server, or the command may have left it running behind.
    /// </summary>
    internal TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the folder the shells write the numbers of their process groups to.
    /// </summary>
    internal string NumberFolder { get; init; } = Path.GetTempPath();

    /// <inheritdoc />
    public async Task Start(Uri address, string command, IReadOnlyDictionary<string, string?> variables, Func<CancellationToken, Task<bool>> answers, TimeSpan? limit = null, CancellationToken cancellation = default)
    {
        (Process process, Task<string> errors, ProcessGroup group) = Launch(address, command, variables);
        using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        TimeSpan allowed = limit ?? Limit;
        waiting.CancelAfter(allowed);
        long? ended = null;

        try
        {
            while (!await answers(waiting.Token))
            {
                if (process.IsGone)
                {
                    ended ??= Stopwatch.GetTimestamp();
                }

                if (ended is { } since && Stopwatch.GetElapsedTime(since) >= Grace)
                {
                    string reason = await errors.ReadEnding();
                    throw Failed(address, reason.Length > 0 ? $"it ended: {reason}" : "it ended");
                }

                await Task.Delay(Interval, waiting.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            // One that ended says why, also where the limit is shorter than it is still waited for.
            if (process.IsGone && await errors.ReadEnding() is { Length: > 0 } reason)
            {
                throw Failed(address, $"it ended: {reason}");
            }

            throw Failed(address, $"it did not answer within {allowed.TotalMinutes:0.##} minutes");
        }
        finally
        {
            // By now the shell has told its number, which is all its file is for.
            group.Settle();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            isDisposed = true;

            foreach ((Process process, ProcessGroup group) in launched)
            {
                // The number of a group whose command ended long ago, and left nothing, may be someone else's by now.
                bool isRunning = !process.IsGone;

                if (isRunning)
                {
                    process.End();
                }

                // Also what a command left running behind it.
                if (isRunning || group.IsRunning)
                {
                    group.End();
                }

                group.Settle();
            }

            launched.Clear();
            started.Clear();
        }
    }

    // One whose command ended and left nothing is done with. The caller holds the lock.
    private void Forget()
    {
        foreach ((Process process, ProcessGroup group) in launched.Where(entry => entry.Process.IsGone && !entry.Group.IsRunning).ToList())
        {
            group.Settle();
            launched.Remove((process, group));
        }
    }

    private (Process Process, Task<string> Errors, ProcessGroup Group) Launch(Uri address, string command, IReadOnlyDictionary<string, string?> variables)
    {
        lock (gate)
        {
            if (isDisposed)
            {
                throw new PromptException(PromptFailureKind.Disposed, "The prompter was closed.");
            }

            if (started.TryGetValue(address, out (Process Process, Task<string> Errors, ProcessGroup Group) running) && !running.Process.IsGone)
            {
                return running;
            }

            string leader = Path.Combine(NumberFolder, $"liveai-{Guid.NewGuid():N}.pid");
            ProcessStartInfo start = new(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh") { WorkingDirectory = Path.GetTempPath() };

            if (OperatingSystem.IsWindows())
            {
                start.Arguments = $"/d /s /c \"{command}\"";
            }
            else
            {
                // The shell leads the group the command runs in, and tells its number before it becomes the shell of the command.
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add("{ echo $$ >\"$1\"; } 2>/dev/null; exec /bin/sh -c \"$0\"");
                start.ArgumentList.Add(command);
                start.ArgumentList.Add(leader);
            }

            start.Give(variables);
            Forget();
            Process process = runner.Start("The model server", start);
            ProcessGroup group = new(leader);
            group.Add(process);
            launched.Add((process, group));
            process.CloseInput();
            _ = process.StandardOutput.ReadTail();
            return started[address] = (process, process.StandardError.ReadTail(), group);
        }
    }

    private PromptException Failed(Uri address, string reason)
        => new(PromptFailureKind.Connection, $"The model server at {address} could not be started: {reason}.");
}
