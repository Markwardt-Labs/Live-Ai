namespace Markwardt.LiveAi;

/// <summary>
/// Everything the <see cref="Prompter" /> has to know about one provider, for one setup in one environment. A new provider adds one implementation and one case in <see cref="Factory" />.
/// </summary>
internal interface IProviderDefinition
{
    /// <summary>
    /// Makes the definition of the provider a setup is for.
    /// </summary>
    interface IFactory
    {
        /// <summary>
        /// Makes the definition.
        /// </summary>
        /// <param name="setup">The setup, whose type says which provider it is.</param>
        /// <param name="environment">Where the tools are and what is used when the setup leaves it out.</param>
        /// <returns>The definition.</returns>
        /// <exception cref="PromptException">The setup is of a kind the library does not know, or the variables of the environment cannot be used.</exception>
        IProviderDefinition Create(PromptSetup setup, PromptEnvironment environment);
    }

    /// <inheritdoc cref="IFactory" />
    /// <param name="servers">Starts the model servers the environment has commands for, or <see langword="null" /> to start none.</param>
    sealed class Factory(ILocalServerHost? servers = null) : IFactory
    {
        /// <inheritdoc />
        public IProviderDefinition Create(PromptSetup setup, PromptEnvironment environment)
        {
            environment.CheckVariables();

            return setup switch
            {
                ClaudeSetup claude => new ClaudeDefinition(claude, environment),
                CodexSetup codex => new CodexDefinition(codex, environment),
                LocalSetup local => new LocalDefinition(local, environment, servers),
                CopilotSetup copilot => new CopilotDefinition(copilot, environment),
                _ => throw PromptException.BadSetup($"{setup.GetType().Name} is not a kind of session setup the library knows.")
            };
        }
    }

    /// <summary>
    /// Gets the provider.
    /// </summary>
    PromptProvider Provider { get; }

    /// <summary>
    /// Gets the model that was asked for at each capability, or <see langword="null" /> to have the library choose.
    /// </summary>
    PromptCapabilityModels? PreferredModels { get; }

    /// <summary>
    /// Gets the API key of the setup itself, or <see langword="null" />.
    /// </summary>
    string? ApiKey { get; }

    /// <summary>
    /// Gets the address of the setup itself, or <see langword="null" />, also when the provider takes none.
    /// </summary>
    Uri? Address { get; }

    /// <summary>
    /// Gets the API key the environment has for the provider, or <see langword="null" />.
    /// </summary>
    string? EnvironmentKey { get; }

    /// <summary>
    /// Gets the address the environment has for the provider, or <see langword="null" />, also when the provider takes none.
    /// </summary>
    Uri? EnvironmentAddress { get; }

    /// <summary>
    /// Gets the variables of the application that the provider's tool is not given.
    /// </summary>
    IToolVariables Variables { get; }

    /// <summary>
    /// Gets a text that is the same for two setups exactly when one engine serves both.
    /// </summary>
    string EngineKey { get; }

    /// <summary>
    /// Gets the server on this machine or its network that the models run on, which takes only so many prompts at once, or <see langword="null" /> for a service that takes any number.
    /// </summary>
    Uri? LocalServer => null;

    /// <summary>
    /// Gets the command that starts the provider's tool.
    /// </summary>
    string Command { get; }

    /// <summary>
    /// Gets the folder of the account the setup names, or <see langword="null" /> for the machine's own.
    /// </summary>
    string? Account { get; }

    /// <summary>
    /// Gets the folders the machine's own sign-in can be in: the one of the environment, and those the tool uses by itself.
    /// </summary>
    IReadOnlyList<string> MachineFolders { get; }

    /// <summary>
    /// Refuses a setup that cannot be run.
    /// </summary>
    /// <exception cref="PromptException">A model of a capability is missing or blank, or the address is not one. The account the setup names has to have been signed in to, or it is <see cref="PromptFailureKind.Authentication" /> (<c>missing_account</c>).</exception>
    void Check();

    /// <summary>
    /// Makes the setup with another API key and address, where the provider takes them.
    /// </summary>
    /// <param name="apiKey">The API key, or <see langword="null" /> for none.</param>
    /// <param name="address">The address, or <see langword="null" /> for none.</param>
    /// <returns>The setup.</returns>
    PromptSetup With(string? apiKey, Uri? address);

    /// <summary>
    /// Makes the engine that drives the provider's tool.
    /// </summary>
    /// <returns>The engine.</returns>
    IPromptEngine CreateEngine();

    /// <summary>
    /// Makes what works with the sign-in of the account.
    /// </summary>
    /// <returns>The account, or <see langword="null" /> for a provider without any.</returns>
    IProviderAccount? CreateAccount();
}

/// <summary>
/// What the providers share: the checks, and what a setup takes from the environment.
/// </summary>
internal static class ProviderDefinitionExtensions
{
    extension(IProviderDefinition definition)
    {
        /// <summary>
        /// Gets what a new session with the setup takes from the environment: the API key and the address, where the setup has none of its own and the provider takes them.
        /// </summary>
        public PromptEnvironmentParts Taken => (definition.ApiKey is null && definition.EnvironmentKey is not null ? PromptEnvironmentParts.ApiKey : PromptEnvironmentParts.None)
            | (definition.Address is null && definition.EnvironmentAddress is not null ? PromptEnvironmentParts.Address : PromptEnvironmentParts.None);

        /// <summary>
        /// Gets what a helper, or a session that is given another setup, takes from the environment. A setup with a key of its own takes nothing: an address from the current environment could send a stored key to another server.
        /// </summary>
        public PromptEnvironmentParts TakenByHelper => definition.ApiKey is null ? definition.Taken : PromptEnvironmentParts.None;

        /// <summary>
        /// Gives the setup with what it takes, or took before, from the environment, as the environment has it now. A key and an address of the environment belong together, so its address comes with its key, while a setup that took nothing gets nothing.
        /// </summary>
        /// <param name="taken">What came from the environment.</param>
        /// <returns>The setup to run with, which lacks what the environment no longer has (see <see cref="Missing" />).</returns>
        public PromptSetup Filled(PromptEnvironmentParts taken)
            => definition.With(definition.KeyWith(taken), definition.Address ?? (taken == PromptEnvironmentParts.None ? null : definition.EnvironmentAddress));

        /// <summary>
        /// Gives the API key to run with, as <see cref="Filled" /> does.
        /// </summary>
        /// <param name="taken">What came from the environment.</param>
        /// <returns>The API key, or <see langword="null" /> for the tool's own sign in.</returns>
        public string? KeyWith(PromptEnvironmentParts taken)
            => definition.ApiKey ?? (taken.HasFlag(PromptEnvironmentParts.ApiKey) ? definition.EnvironmentKey : null);

        /// <summary>
        /// Says what a setup took from the environment that the environment no longer has, and without which it would run on another sign in or send its key to another server.
        /// </summary>
        /// <param name="taken">What came from the environment.</param>
        /// <returns>The failure, or <see langword="null" /> when nothing is missing.</returns>
        public PromptFailure? Missing(PromptEnvironmentParts taken)
        {
            string? missing = taken.HasFlag(PromptEnvironmentParts.ApiKey)
                ? definition.EnvironmentKey is null ? "API key" : null
                : taken.HasFlag(PromptEnvironmentParts.Address) && definition.EnvironmentAddress is null ? "address" : null;

            return missing is null ? null : new PromptFailure { Kind = PromptFailureKind.Authentication, Message = $"The session was set up with the {missing} of the environment, which has none now. Set it in the environment of the prompter again.", Code = "missing_environment", IsRetryable = false };
        }

        /// <summary>
        /// Says why the setup cannot be run, as <see cref="IProviderDefinition.Check" /> finds it.
        /// </summary>
        /// <returns>The failure, or <see langword="null" /> when it can be run.</returns>
        public PromptFailure? Problem()
        {
            try
            {
                definition.Check();
                return null;
            }
            catch (PromptException exception)
            {
                return exception.Failure;
            }
        }

        /// <summary>
        /// Refuses an address that is not a whole web address.
        /// </summary>
        /// <param name="address">The address, or <see langword="null" />.</param>
        /// <exception cref="PromptException">The address is not an absolute <c>http</c> or <c>https</c> one.</exception>
        public void CheckAddress(Uri? address)
        {
            if (address is not null && !(address.IsAbsoluteUri && address.Scheme is "http" or "https"))
            {
                throw PromptException.BadSetup("The address of the API has to be an absolute http or https address.");
            }
        }

        /// <summary>
        /// Refuses a key that is blank, which a setup that means the sign-in leaves out.
        /// </summary>
        /// <exception cref="PromptException">The key is blank.</exception>
        public void CheckKey()
        {
            if (definition.ApiKey is { } key && string.IsNullOrWhiteSpace(key))
            {
                throw PromptException.BadSetup("The API key is blank. Leave it out (null) to use the sign-in or the key of the environment.");
            }
        }

        /// <summary>
        /// Refuses an account that is not a full path, as it is stored and may be used from another folder later.
        /// </summary>
        /// <exception cref="PromptException">The account is not a full path.</exception>
        public void CheckAccount()
        {
            if (definition.Account is { } account && !Path.IsPathFullyQualified(account))
            {
                throw PromptException.BadSetup("The account has to be the full path of a folder.");
            }
        }

        /// <summary>
        /// Refuses connectors that are blank, or that no sign-in comes with.
        /// </summary>
        /// <param name="connectors">The connectors, or <see langword="null" />.</param>
        /// <exception cref="PromptException">A connector is blank, or the setup runs on an API key.</exception>
        public void CheckConnectors(IReadOnlyList<string>? connectors)
        {
            if (connectors is null or { Count: 0 })
            {
                return;
            }

            if (connectors.Any(string.IsNullOrWhiteSpace))
            {
                throw PromptException.BadSetup("A connector needs a name.");
            }

            if ((definition.ApiKey ?? definition.EnvironmentKey) is not null)
            {
                throw PromptException.BadSetup("Connectors belong to the sign-in of an account, and the setup runs on an API key.");
            }
        }

        /// <summary>
        /// Tells whether the setup is for the machine's own sign-in, by naming no account or the folder it is in.
        /// </summary>
        /// <returns>Whether it is.</returns>
        public bool IsMachine()
            => definition.Account is not { } account || definition.MachineFolders.Any(folder => string.Equals(Real(folder), Real(account), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Says that the account the setup names was never signed in to. The tools would make its folder, or fail in words of their own.
        /// </summary>
        /// <returns>The failure, or <see langword="null" /> when its folder is there or none is named.</returns>
        public PromptFailure? MissingAccount()
            => definition.Account is { } account && !Directory.Exists(account) ? account.NoAccount() : null;

        /// <summary>
        /// Refuses an account that was never signed in to.
        /// </summary>
        /// <exception cref="PromptException">Its folder is not there.</exception>
        public void CheckAccountFolder()
        {
            if (definition.MissingAccount() is { } missing)
            {
                throw new PromptException(missing);
            }
        }

        /// <summary>
        /// Refuses to change the machine's own sign-in, which the caller has to say it means.
        /// </summary>
        /// <param name="allowMachine">Whether the caller does.</param>
        /// <exception cref="ArgumentException">The setup is for it, and the caller does not.</exception>
        public void CheckChange(bool allowMachine)
        {
            if (!allowMachine && definition.IsMachine())
            {
                throw new ArgumentException("The setup is for the machine's own sign-in. Name the folder of an account.", "setup");
            }
        }

        /// <summary>
        /// Refuses to delete or take over a folder that holds the user's own files: the home folder, a folder the machine's sign-in can be in, or one that holds either.
        /// </summary>
        /// <exception cref="ArgumentException">The account is such a folder.</exception>
        public void CheckOwnFolder()
        {
            StringComparison comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            string account = Real(definition.Account!);
            string inside = Path.EndsInDirectorySeparator(account) ? account : account + Path.DirectorySeparatorChar;

            if (definition.MachineFolders.Append(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).Where(folder => folder.Length > 0).Select(folder => Real(folder)).Any(folder => string.Equals(folder, account, comparison) || folder.StartsWith(inside, comparison)))
            {
                throw new ArgumentException("The folder of the account holds the user's own files or the machine's sign-in. Name a folder of its own.", "setup");
            }
        }

        /// <summary>
        /// Refuses preferred models that leave a capability blank.
        /// </summary>
        /// <exception cref="PromptException">A capability is blank.</exception>
        public void CheckPreferredModels()
        {
            if (definition.PreferredModels is { } models && new[] { models.Fast, models.Balanced, models.Strong, models.Max }.Any(string.IsNullOrWhiteSpace))
            {
                throw PromptException.BadSetup("Every capability needs the name of a model to run.");
            }
        }
    }

    extension(ConcurrentDictionary<string, IPromptPlaces> places)
    {
        /// <summary>
        /// Finds the places of the server of a provider, which everything that runs there shares.
        /// </summary>
        /// <param name="definition">The provider.</param>
        /// <param name="limit">Gives how many prompts run there at once.</param>
        /// <returns>The places, or <see langword="null" /> when it takes any number of prompts.</returns>
        public IPromptPlaces? Of(IProviderDefinition definition, Func<int> limit)
            => definition.LocalServer is { } server ? places.GetOrAdd(server.Authority, _ => new PromptPlaces(limit)) : null;
    }

    extension(string account)
    {
        /// <summary>
        /// Describes an account that was never signed in to.
        /// </summary>
        /// <returns>The failure.</returns>
        public PromptFailure NoAccount()
            => new() { Kind = PromptFailureKind.Authentication, Message = $"There is no account at '{account}'. Sign in to it first.", Code = "missing_account", IsRetryable = false };
    }

    // Every link on the way is followed, not only one at the end.
    private static string Real(string folder, int depth = 0)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        if (depth > 40 || Path.GetDirectoryName(path) is not { } parent)
        {
            return path;
        }

        string entry = Path.Combine(Real(parent, depth + 1), Path.GetFileName(path));

        try
        {
            return new DirectoryInfo(entry) is { LinkTarget: not null } link && link.ResolveLinkTarget(true) is { } target ? Real(target.FullName, depth + 1) : entry;
        }
        catch (IOException)
        {
            return entry;
        }
    }
}
