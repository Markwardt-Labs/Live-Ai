namespace Markwardt.LiveAi;

/// <inheritdoc cref="IProviderDefinition" />
/// <param name="setup">The setup.</param>
/// <param name="environment">The environment.</param>
internal sealed class ClaudeDefinition(ClaudeSetup setup, PromptEnvironment environment) : IProviderDefinition
{
    /// <inheritdoc />
    public PromptSetup Keyed => setup with { ApiKey = setup.ApiKey ?? environment.ClaudeApiKey, BaseUrl = setup.BaseUrl ?? environment.ClaudeBaseUrl };

    /// <inheritdoc />
    public IToolVariables Variables { get; } = new ClaudeVariables();

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels => setup.Models;

    /// <inheritdoc />
    public string? ApiKey => setup.ApiKey;

    /// <inheritdoc />
    public string EngineKey => $"claude|{environment.ClaudeCommand}|{environment.ClaudeConfigFolder}|{setup.Models}|{setup.BaseUrl}";

    /// <inheritdoc />
    public void Check()
    {
        this.CheckPreferredModels();
        this.CheckAddress(setup.BaseUrl);
    }

    /// <inheritdoc />
    public IPromptEngine CreateEngine()
        => new ClaudeEngine(environment.ClaudeCommand, environment.ClaudeConfigFolder) { PreferredModels = setup.Models, BaseUrl = setup.BaseUrl, Variables = Variables };
}
