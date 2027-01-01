namespace Markwardt.LiveAi;

/// <inheritdoc cref="IPromptSignIn" />
internal sealed class PromptSignIn : IPromptSignIn
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptSignIn" /> class, which waits for the end from now on.
    /// </summary>
    /// <param name="flow">The provider's side, which is ended with the sign-in.</param>
    /// <param name="read">Reads who was signed in.</param>
    /// <param name="progress">Told each state, or <see langword="null" />.</param>
    /// <param name="time">The clock the sign-in expires by.</param>
    public PromptSignIn(ISignInFlow flow, Func<CancellationToken, Task<PromptAccount?>> read, IProgress<PromptSignInState>? progress, TimeProvider time)
    {
        this.flow = flow;
        this.progress = progress;
        ExpiresAt = time.GetUtcNow() + flow.Lifetime;
        expiring = new CancellationTokenSource(flow.Lifetime, time);

        // An application that only watches the state does not look at the task.
        _ = completion.Task.ContinueWith(ended => ended.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        progress?.Report(PromptSignInState.Waiting);
        running = Task.Run(() => Run(read));
    }

    private readonly ISignInFlow flow;

    private readonly IProgress<PromptSignInState>? progress;

    private readonly CancellationTokenSource canceling = new();

    private readonly CancellationTokenSource expiring;

    private readonly TaskCompletionSource<PromptAccount> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly Task running;

    private readonly Lock gate = new();

    private PromptSignInState state;

    /// <inheritdoc />
    public Uri Address => flow.Address;

    /// <inheritdoc />
    public string? Code => flow.Code;

    /// <inheritdoc />
    public bool NeedsCode => flow.NeedsCode;

    /// <inheritdoc />
    public DateTimeOffset ExpiresAt { get; }

    /// <inheritdoc />
    public PromptSignInState State
    {
        get
        {
            lock (gate)
            {
                return state;
            }
        }
    }

    /// <inheritdoc />
    public Task<PromptAccount> Completion => completion.Task;

    /// <inheritdoc />
    public async Task Enter(string code, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        lock (gate)
        {
            if (!NeedsCode || state != PromptSignInState.Waiting)
            {
                throw new PromptException(PromptFailureKind.WrongState, !NeedsCode ? "This sign-in takes no code." : state == PromptSignInState.Checking ? "The sign-in has a code already." : "The sign-in has ended.");
            }

            state = PromptSignInState.Checking;
        }

        progress?.Report(PromptSignInState.Checking);

        try
        {
            await flow.Enter(code.Trim(), cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            lock (gate)
            {
                state = state == PromptSignInState.Checking ? PromptSignInState.Waiting : state;
            }

            throw;
        }
    }

    /// <inheritdoc />
    public async Task Cancel()
    {
        await canceling.CancelAsync();
        await running;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
        => await Cancel();

    private async Task Run(Func<CancellationToken, Task<PromptAccount?>> read)
    {
        using CancellationTokenSource ended = CancellationTokenSource.CreateLinkedTokenSource(canceling.Token, expiring.Token);

        try
        {
            try
            {
                await flow.Wait(ended.Token);
            }
            finally
            {
                await flow.DisposeAsync();
            }

            // The account is signed in now, whatever comes of asking who it is.
            PromptAccount account = await Who(read);
            End(PromptSignInState.Completed, () => completion.SetResult(account));
        }
        catch (OperationCanceledException) when (canceling.IsCancellationRequested)
        {
            End(PromptSignInState.Canceled, () => completion.SetCanceled(canceling.Token));
        }
        catch (OperationCanceledException)
        {
            End(PromptSignInState.Expired, () => completion.SetException(new PromptException(new PromptFailure { Kind = PromptFailureKind.Authentication, Message = "The sign-in was not finished in time.", Code = "sign_in_expired", IsRetryable = true })));
        }
        catch (Exception exception)
        {
            End(PromptSignInState.Failed, () => completion.SetException(new PromptException(new PromptFailure { Kind = PromptFailureKind.Authentication, Message = exception.Message, Code = "sign_in_failed", IsRetryable = true }, null, exception)));
        }
        finally
        {
            expiring.Dispose();
        }
    }

    private async Task<PromptAccount> Who(Func<CancellationToken, Task<PromptAccount?>> read)
    {
        PromptAccount? account;

        try
        {
            account = await read(CancellationToken.None);
        }
        catch (PromptException)
        {
            return new PromptAccount();
        }

        return account ?? throw new PromptException("The tool reported that it is signed in, but has no account.");
    }

    private void End(PromptSignInState end, Action complete)
    {
        lock (gate)
        {
            state = end;
        }

        complete();
        progress?.Report(end);
    }
}
