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
        /// <exception cref="ArgumentException">The setup is of a kind the library does not know.</exception>
        IProviderDefinition Create(PromptSetup setup, PromptEnvironment environment);
    }

    /// <inheritdoc cref="IFactory" />
    sealed class Factory : IFactory
    {
        /// <inheritdoc />
        public IProviderDefinition Create(PromptSetup setup, PromptEnvironment environment)
            => setup switch
            {
                ClaudeSetup claude => new ClaudeDefinition(claude, environment),
                CodexSetup codex => new CodexDefinition(codex, environment),
                LocalSetup local => new LocalDefinition(local, environment),
                CopilotSetup copilot => new CopilotDefinition(copilot, environment),
                _ => throw new ArgumentException($"{setup.GetType().Name} is not a kind of session setup the library knows.", nameof(setup))
            };
    }

    /// <summary>
    /// Gets the setup, with the API key and the address of the environment where it has none of its own and the provider takes them.
    /// </summary>
    PromptSetup Keyed { get; }

    /// <summary>
    /// Gets the model that was asked for at each capability, or <see langword="null" /> to have the library choose.
    /// </summary>
    PromptCapabilityModels? PreferredModels { get; }

    /// <summary>
    /// Gets the API key of the setup itself, or <see langword="null" />.
    /// </summary>
    string? ApiKey { get; }

    /// <summary>
    /// Gets the variables of the application that the provider's tool is not given.
    /// </summary>
    IToolVariables Variables { get; }

    /// <summary>
    /// Gets a text that is the same for two setups exactly when one engine serves both.
    /// </summary>
    string EngineKey { get; }

    /// <summary>
    /// Refuses a setup that cannot be run.
    /// </summary>
    /// <exception cref="ArgumentException">A model of a capability is missing or blank, or the address is not one.</exception>
    void Check();

    /// <summary>
    /// Makes the engine that drives the provider's tool.
    /// </summary>
    /// <returns>The engine.</returns>
    IPromptEngine CreateEngine();
}

/// <summary>
/// The check of the models of the capabilities that the providers share.
/// </summary>
internal static class ProviderDefinitionExtensions
{
    extension(IProviderDefinition definition)
    {
        /// <summary>
        /// Gets the setup a helper runs with. A choice with a key of its own keeps its address too: one from the current environment could send a stored key to another server.
        /// </summary>
        /// <param name="setup">The setup of the choice.</param>
        /// <returns>The setup to run with.</returns>
        public PromptSetup ForHelper(PromptSetup setup)
            => definition.ApiKey is null ? definition.Keyed : setup;

        /// <summary>
        /// Refuses an address that is not a whole web address.
        /// </summary>
        /// <param name="address">The address, or <see langword="null" />.</param>
        /// <exception cref="ArgumentException">The address is not an absolute <c>http</c> or <c>https</c> one.</exception>
        public void CheckAddress(Uri? address)
        {
            if (address is not null && !(address.IsAbsoluteUri && address.Scheme is "http" or "https"))
            {
                throw new ArgumentException("The address of the API has to be an absolute http or https address.", "setup");
            }
        }

        /// <summary>
        /// Refuses preferred models that leave a capability blank.
        /// </summary>
        /// <exception cref="ArgumentException">A capability is blank.</exception>
        public void CheckPreferredModels()
        {
            if (definition.PreferredModels is { } models && new[] { models.Fast, models.Balanced, models.Strong, models.Max }.Any(string.IsNullOrWhiteSpace))
            {
                throw new ArgumentException("Every capability needs the name of a model to run.", "setup");
            }
        }
    }
}
