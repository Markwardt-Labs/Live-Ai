namespace Markwardt.LiveAi;

/// <inheritdoc cref="IProviderDefinition" />
/// <param name="setup">The setup.</param>
/// <param name="environment">The environment.</param>
internal sealed class CodexDefinition(CodexSetup setup, PromptEnvironment environment) : IProviderDefinition
{
    /// <inheritdoc />
    public PromptSetup Keyed => setup with { ApiKey = setup.ApiKey ?? environment.CodexApiKey, BaseUrl = setup.BaseUrl ?? environment.CodexBaseUrl };

    /// <inheritdoc />
    public IToolVariables Variables { get; } = new CodexVariables();

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels => setup.Models;

    /// <inheritdoc />
    public string? ApiKey => setup.ApiKey;

    /// <inheritdoc />
    public string EngineKey => $"codex|{environment.CodexCommand}|{environment.CodexConfigFolder}|{setup.Models}|{setup.BaseUrl}";

    /// <inheritdoc />
    public void Check()
    {
        this.CheckPreferredModels();
        this.CheckAddress(setup.BaseUrl);
    }

    /// <inheritdoc />
    public IPromptEngine CreateEngine()
        => new CodexEngine(environment.CodexCommand, environment.CodexConfigFolder) { PreferredModels = setup.Models, BaseUrl = setup.BaseUrl, Variables = Variables };
}
