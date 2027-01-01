namespace Markwardt.LiveAi.Testing;

/// <summary>
/// A sign-in of <see cref="FakePromptAccounts" />, in which the test plays the person and the provider. One for Claude Code needs a code, the others have one to enter, as with the real tools. It expires by the clock of the prompter.
/// </summary>
public sealed class FakePromptSignIn : IPromptSignIn
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FakePromptSignIn" /> class.
    /// </summary>
    /// <param name="needsCode">Whether a code is brought back.</param>
    /// <param name="store">Keeps the account that is signed in.</param>
    /// <param name="progress">Told each state, or <see langword="null" />.</param>
    /// <param name="time">The clock it expires by.</param>
    internal FakePromptSignIn(bool needsCode, Action<PromptAccount> store, IProgress<PromptSignInState>? progress, TimeProvider time)
    {
        flow = new Flow(needsCode);
        signIn = new PromptSignIn(flow, async _ =>
        {
            PromptAccount account = await flow.Ended.Task;
            store(account);
            return account;
        }, progress, time);
    }

    private readonly Flow flow;

    private readonly PromptSignIn signIn;

    /// <summary>
    /// Gets the code that was given to <see cref="Enter" />, or <see langword="null" />.
    /// </summary>
    public string? Entered => flow.Entered;

    /// <inheritdoc />
    public Uri Address => signIn.Address;

    /// <inheritdoc />
    public string? Code => signIn.Code;

    /// <inheritdoc />
    public bool NeedsCode => signIn.NeedsCode;

    /// <inheritdoc />
    public DateTimeOffset ExpiresAt => signIn.ExpiresAt;

    /// <inheritdoc />
    public PromptSignInState State => signIn.State;

    /// <inheritdoc />
    public Task<PromptAccount> Completion => signIn.Completion;

    /// <summary>
    /// Has the sign-in succeed, which shows in <see cref="Completion" />. Nothing happens once it has ended.
    /// </summary>
    /// <param name="account">Who signed in.</param>
    public void Complete(PromptAccount account)
        => flow.Ended.TrySetResult(account);

    /// <summary>
    /// Has the provider refuse the sign-in. Nothing happens once it has ended.
    /// </summary>
    /// <param name="reason">Why.</param>
    public void Fail(string reason)
        => flow.Ended.TrySetException(new PromptException(reason));

    /// <inheritdoc />
    public Task Enter(string code, CancellationToken cancellation = default)
        => signIn.Enter(code, cancellation);

    /// <inheritdoc />
    public Task Cancel()
        => signIn.Cancel();

    /// <inheritdoc />
    public ValueTask DisposeAsync()
        => signIn.DisposeAsync();

    private sealed class Flow(bool needsCode) : ISignInFlow
    {
        public TaskCompletionSource<PromptAccount> Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Entered { get; private set; }

        public Uri Address { get; } = new("https://example.com/sign-in");

        public string? Code => needsCode ? null : "FAKE-CODE";

        public bool NeedsCode => needsCode;

        public TimeSpan Lifetime { get; } = TimeSpan.FromMinutes(15);

        public Task Wait(CancellationToken cancellation = default)
            => Ended.Task.WaitAsync(cancellation);

        public Task Enter(string code, CancellationToken cancellation = default)
        {
            Entered = code;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
            => ValueTask.CompletedTask;
    }
}
