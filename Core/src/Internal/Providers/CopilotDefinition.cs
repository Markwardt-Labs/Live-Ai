namespace Markwardt.LiveAi;

/// <inheritdoc cref="IProviderDefinition" />
/// <param name="setup">The setup.</param>
/// <param name="environment">The environment.</param>
internal sealed class CopilotDefinition(CopilotSetup setup, PromptEnvironment environment) : IProviderDefinition
{
    /// <inheritdoc />
    public PromptSetup Keyed => setup with { ApiKey = setup.ApiKey ?? environment.CopilotApiKey };

    /// <inheritdoc />
    public IToolVariables Variables { get; } = new CopilotVariables();

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels => setup.Models;

    /// <inheritdoc />
    public string? ApiKey => setup.ApiKey;

    /// <inheritdoc />
    public string EngineKey => $"copilot|{environment.CopilotCommand}|{environment.CopilotConfigFolder}|{setup.Models}";

    /// <inheritdoc />
    public void Check()
        => this.CheckPreferredModels();

    /// <inheritdoc />
    public IPromptEngine CreateEngine()
        => new CopilotEngine(environment.CopilotCommand, environment.CopilotConfigFolder) { PreferredModels = setup.Models, Variables = Variables };
}
