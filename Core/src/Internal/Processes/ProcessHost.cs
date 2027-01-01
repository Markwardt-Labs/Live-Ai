namespace Markwardt.LiveAi;

/// <summary>
/// Owns the running process of a tool that holds a conversation: whether it runs, its end, and what it wrote to its standard error.
/// </summary>
internal interface IProcessHost : IAsyncDisposable
{
    /// <summary>
    /// Gets a value indicating whether the process is still running and was not stopped.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Gets a value indicating whether the process was found to have ended by itself, which <see cref="Ended" /> does, and was not stopped before.
    /// </summary>
    bool HasDied { get; }

    /// <summary>
    /// Ends the process at once, with everything it started.
    /// </summary>
    void Stop();

    /// <summary>
    /// Tells why the process ended, once its output has. It is given a moment to exit, as its output closes shortly before that, and is not ended by this.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The failure, which has what the process wrote to its standard error, or only says that the tool stopped.</returns>
    Task<PromptFailure> Ended(CancellationToken cancellation = default);

    /// <summary>
    /// Ends the process because it left a request unanswered for too long, since what it says from then on can no longer be told apart.
    /// </summary>
    /// <returns>The failure.</returns>
    PromptFailure Unanswered();
}

/// <inheritdoc />
/// <param name="name">The name of the tool, used in messages.</param>
/// <param name="process">The started process, whose streams are redirected. It is disposed with this.</param>
internal sealed class ProcessHost(string name, Process process) : IProcessHost
{
    private readonly object gate = new();

    private readonly Task<string> errors = process.StandardError.ReadTail();

    private readonly TimeSpan moment = TimeSpan.FromSeconds(1);

    private readonly TimeSpan grace = TimeSpan.FromSeconds(5);

    private bool stopped;

    private bool died;

    private Task? closing;

    /// <inheritdoc />
    public bool IsRunning
    {
        get
        {
            lock (gate)
            {
                // The system can report a process that was just killed as running for a moment.
                return !stopped && !process.IsGone;
            }
        }
    }

    /// <inheritdoc />
    public bool HasDied
    {
        get
        {
            lock (gate)
            {
                return died;
            }
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            stopped = true;
        }

        process.End();
    }

    /// <inheritdoc />
    public async Task<PromptFailure> Ended(CancellationToken cancellation = default)
    {
        lock (gate)
        {
            died |= !stopped;
        }

        return await (await Exits(moment, cancellation) ? errors : Task.FromResult(string.Empty)).ReadFailure(name);
    }

    /// <inheritdoc />
    public PromptFailure Unanswered()
    {
        Stop();
        return new PromptFailure { Kind = PromptFailureKind.Unknown, Message = $"{name} did not answer a request in time." };
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Task closed;

        lock (gate)
        {
            closed = closing ??= Close();
        }

        await closed;
    }

    private async Task Close()
    {
        // Not under the lock of the caller.
        await Task.Yield();
        process.CloseInput();

        if (!await Exits(grace))
        {
            Stop();
        }

        process.Dispose();
    }

    private async Task<bool> Exits(TimeSpan limit, CancellationToken cancellation = default)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(limit);

        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return process.IsGone;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
