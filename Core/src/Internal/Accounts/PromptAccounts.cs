namespace Markwardt.LiveAi;

/// <inheritdoc cref="IPromptAccounts" />
/// <param name="environment">Gets where the tools are.</param>
/// <param name="time">The clock a sign-in expires by.</param>
internal sealed class PromptAccounts(Func<PromptEnvironment> environment, TimeProvider time) : IPromptAccounts
{
    private readonly IProviderDefinition.IFactory definitions = new IProviderDefinition.Factory();

    /// <inheritdoc />
    public async Task<PromptAccount?> Get(PromptSetup setup, CancellationToken cancellation = default)
    {
        IProviderDefinition definition = Defined(setup);
        IProviderAccount account = Open(definition);
        return definition.MissingAccount() is null ? await account.Read(cancellation) : null;
    }

    /// <inheritdoc />
    public async Task<IPromptSignIn> SignIn(PromptSetup setup, bool allowMachine = false, IProgress<PromptSignInState>? progress = null, CancellationToken cancellation = default)
    {
        IProviderDefinition definition = Defined(setup);
        IProviderAccount account = Open(definition);
        definition.CheckChange(allowMachine);

        if (definition.Account is { } folder)
        {
            new AccountFolder(folder).Make();
        }

        return new PromptSignIn(await account.SignIn(cancellation), account.Read, progress, time);
    }

    /// <inheritdoc />
    public async Task SignOut(PromptSetup setup, bool allowMachine = false, CancellationToken cancellation = default)
    {
        IProviderDefinition definition = Defined(setup);
        IProviderAccount account = Open(definition);
        definition.CheckChange(allowMachine);

        if (definition.MissingAccount() is null)
        {
            await account.SignOut(cancellation);
        }
    }

    /// <inheritdoc />
    public async Task Adopt(PromptSetup setup, CancellationToken cancellation = default)
    {
        IProviderDefinition definition = Defined(setup);
        IProviderAccount account = Open(definition);
        definition.CheckChange(false);
        definition.CheckOwnFolder();

        // Reading an account of GitHub Copilot makes things in its folder, so one without its file is not looked into.
        bool isEmpty = definition.Provider == PromptProvider.Copilot && !File.Exists(Path.Combine(definition.Account!, "config.json"));

        if (isEmpty || definition.MissingAccount() is not null || await account.Read(cancellation) is null)
        {
            throw new PromptException(PromptFailureKind.Authentication, "The account is not signed in to, so its folder is not taken over.", "missing_account");
        }

        new AccountFolder(definition.Account!).Adopt();
    }

    /// <inheritdoc />
    public async Task<bool> Forget(PromptSetup setup, CancellationToken cancellation = default)
    {
        IProviderDefinition definition = Defined(setup);
        IProviderAccount account = Open(definition);
        definition.CheckChange(false);
        definition.CheckOwnFolder();
        IAccountFolder folder = new AccountFolder(definition.Account!);

        if (!folder.Check())
        {
            return false;
        }

        try
        {
            await account.SignOut(cancellation);
        }
        catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.ToolMissing)
        {
            // Without the tool the sign-in still goes with the folder.
        }

        folder.Delete();
        return true;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptConnector>> ListConnectors(PromptSetup setup, CancellationToken cancellation = default)
    {
        IProviderDefinition definition = Defined(setup);
        IProviderAccount account = Open(definition);
        return definition.MissingAccount() is null ? await account.ListConnectors(cancellation) : [];
    }

    private IProviderDefinition Defined(PromptSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        IProviderDefinition definition = definitions.Create(setup, environment());
        definition.CheckAccount();
        return definition;
    }

    private IProviderAccount Open(IProviderDefinition definition)
        => definition.CreateAccount() ?? throw new PromptException(PromptFailureKind.Unsupported, "Local models have no account.");
}
