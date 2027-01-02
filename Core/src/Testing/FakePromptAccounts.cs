namespace Markwardt.LiveAi.Testing;

/// <summary>
/// The <see cref="IPromptAccounts" /> of a <see cref="FakePrompter" />, which keeps the accounts in memory and touches no folder. A test ends a sign-in with <see cref="FakePromptSignIn.Complete" /> or <see cref="FakePromptSignIn.Fail" />.
/// </summary>
public sealed class FakePromptAccounts : IPromptAccounts
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FakePromptAccounts" /> class.
    /// </summary>
    /// <param name="environment">Gets the environment of the prompter.</param>
    /// <param name="time">Gets its clock.</param>
    internal FakePromptAccounts(Func<PromptEnvironment> environment, Func<TimeProvider> time)
    {
        this.environment = environment;
        this.time = time;
    }

    private readonly Func<PromptEnvironment> environment;

    private readonly Func<TimeProvider> time;

    private readonly IProviderDefinition.IFactory definitions = new IProviderDefinition.Factory();

    private readonly ConcurrentDictionary<(PromptProvider Provider, string? Folder), PromptAccount> accounts = new();

    private readonly ConcurrentDictionary<(PromptProvider Provider, string? Folder), bool> made = new();

    private readonly ConcurrentQueue<FakePromptSignIn> signIns = new();

    /// <summary>
    /// Gets or sets what <see cref="ListConnectors" /> returns: nothing by default.
    /// </summary>
    public Func<PromptSetup, IReadOnlyList<PromptConnector>> Connectors { get; set; } = _ => [];

    /// <summary>
    /// Gets the sign-ins that were started, in order.
    /// </summary>
    public IReadOnlyList<FakePromptSignIn> SignIns => [.. signIns];

    /// <summary>
    /// Has an account signed in, or not.
    /// </summary>
    /// <param name="setup">The tool and the account.</param>
    /// <param name="account">Who it is, or <see langword="null" /> for nobody.</param>
    /// <returns>This, for chaining.</returns>
    public FakePromptAccounts Set(PromptSetup setup, PromptAccount? account)
    {
        (PromptProvider Provider, string? Folder) key = Key(Defined(setup));

        if (account is null)
        {
            accounts.TryRemove(key, out _);
        }
        else
        {
            accounts[key] = account;
            made.TryAdd(key, true);
        }

        return this;
    }

    /// <summary>
    /// Says that the account a setup names was never signed in to, as the library does.
    /// </summary>
    /// <param name="definition">The setup.</param>
    /// <returns>The failure, or <see langword="null" />.</returns>
    internal PromptFailure? Missing(IProviderDefinition definition)
        => definition.Account is { } account && !definition.IsMachine() && !made.ContainsKey(Key(definition)) ? account.NoAccount() : null;

    /// <inheritdoc />
    public Task<PromptAccount?> Get(PromptSetup setup, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        return Task.FromResult(accounts.GetValueOrDefault(Key(Defined(setup))));
    }

    /// <inheritdoc />
    public Task<IPromptSignIn> SignIn(PromptSetup setup, bool allowMachine = false, IProgress<PromptSignInState>? progress = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = Defined(setup);
        definition.CheckChange(allowMachine);
        made.TryAdd(Key(definition), true);
        FakePromptSignIn signIn = new(definition.Provider == PromptProvider.Claude, account => accounts[Key(definition)] = account, progress, time());
        signIns.Enqueue(signIn);
        return Task.FromResult<IPromptSignIn>(signIn);
    }

    /// <inheritdoc />
    public Task SignOut(PromptSetup setup, bool allowMachine = false, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = Defined(setup);
        definition.CheckChange(allowMachine);
        accounts.TryRemove(Key(definition), out _);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task Adopt(PromptSetup setup, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = Defined(setup);
        definition.CheckChange(false);
        definition.CheckOwnFolder();

        if (!accounts.ContainsKey(Key(definition)))
        {
            throw new PromptException(PromptFailureKind.Authentication, "The account is not signed in to, so its folder is not taken over.", "missing_account");
        }

        made[Key(definition)] = default;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> Forget(PromptSetup setup, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = Defined(setup);
        definition.CheckChange(false);
        definition.CheckOwnFolder();
        accounts.TryRemove(Key(definition), out _);
        return Task.FromResult(made.TryRemove(Key(definition), out _));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PromptConnector>> ListConnectors(PromptSetup setup, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        IProviderDefinition definition = Defined(setup);
        return Task.FromResult(definition.Provider == PromptProvider.Copilot ? [] : Connectors(setup));
    }

    private IProviderDefinition Defined(PromptSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        IProviderDefinition definition = definitions.Create(setup, environment());
        definition.CheckAccount();
        return definition.Provider == PromptProvider.Local ? throw new PromptException(PromptFailureKind.Unsupported, "Local models have no account.") : definition;
    }

    private (PromptProvider Provider, string? Folder) Key(IProviderDefinition definition)
        => (definition.Provider, definition.IsMachine() ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(definition.Account!)));
}
