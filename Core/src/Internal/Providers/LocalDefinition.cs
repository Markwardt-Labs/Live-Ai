namespace Markwardt.LiveAi;

/// <inheritdoc cref="IProviderDefinition" />
/// <param name="setup">The setup.</param>
/// <param name="environment">The environment.</param>
internal sealed class LocalDefinition(LocalSetup setup, PromptEnvironment environment) : IProviderDefinition
{
    /// <inheritdoc />
    public PromptSetup Keyed => setup;

    /// <inheritdoc />
    public IToolVariables Variables { get; } = new OpenCodeVariables();

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels => setup.Overrides.Models ?? environment.LocalSettings.Models;

    /// <inheritdoc />
    public string? ApiKey => null;

    /// <inheritdoc />
    public string EngineKey => $"local|{environment.LocalCommand}|{(Server, PreferredModels, Contexts)}";

    private Uri Server => setup.Overrides.Server ?? environment.LocalSettings.Server ?? PromptServerSettings.DefaultServer;

    private PromptCapabilityContexts? Contexts => setup.Overrides.Contexts ?? environment.LocalSettings.Contexts;

    /// <inheritdoc />
    public void Check()
    {
        if (PreferredModels is null)
        {
            throw new ArgumentException("Local models need the model to run for each capability, and neither the environment nor the setup of the session name them.", nameof(setup));
        }

        this.CheckPreferredModels();
    }

    /// <inheritdoc />
    public IPromptEngine CreateEngine()
        => new OpenCodeEngine(environment.LocalCommand, [Server.ToString()], null, PreferredModels, Contexts) { Variables = Variables };
}
