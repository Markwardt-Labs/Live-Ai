namespace Markwardt.LiveAi;

/// <inheritdoc cref="IProviderDefinition" />
/// <param name="setup">The setup.</param>
/// <param name="environment">The environment.</param>
internal sealed class CodexDefinition(CodexSetup setup, PromptEnvironment environment) : IProviderDefinition
{
    /// <inheritdoc />
    public PromptProvider Provider => PromptProvider.Codex;

    /// <inheritdoc />
    /// <remarks>The variables that sign in to a subscription are only for the machine's own sign-in, as they would take the place of that of an account.</remarks>
    public IToolVariables Variables { get; } = setup.Account is null ? new CodexVariables { Given = environment.ToolVariables } : new ToolVariables([.. new CodexVariables().Names, "CODEX_ACCESS_TOKEN"]) { Given = environment.ToolVariables };

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels => setup.Models;

    /// <inheritdoc />
    public string? ApiKey => setup.ApiKey;

    /// <inheritdoc />
    public Uri? Address => setup.BaseUrl;

    /// <inheritdoc />
    public string? EnvironmentKey => setup.Account is null ? environment.CodexApiKey : null;

    /// <inheritdoc />
    public Uri? EnvironmentAddress => setup.Account is null ? environment.CodexBaseUrl : null;

    /// <inheritdoc />
    public string EngineKey => $"codex|{environment.CodexCommand}|{Folder}|{setup.Models}|{setup.BaseUrl}|{string.Join('\n', setup.Connectors ?? [])}|{Variables.Key}";

    /// <inheritdoc />
    public string Command => environment.CodexCommand;

    /// <inheritdoc />
    public string? Account => setup.Account;

    /// <inheritdoc />
    public IReadOnlyList<string> MachineFolders { get; } = [.. ((string?[])[environment.CodexConfigFolder, Environment.GetEnvironmentVariable("CODEX_HOME"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex")]).OfType<string>().Where(folder => folder.Length > 0)];

    private string? Folder => setup.Account ?? environment.CodexConfigFolder;

    /// <inheritdoc />
    public void Check()
    {
        this.CheckPreferredModels();
        this.CheckAddress(setup.BaseUrl);
        this.CheckKey();
        this.CheckAccount();
        this.CheckConnectors(setup.Connectors);
    }

    /// <inheritdoc />
    public PromptSetup With(string? apiKey, Uri? address)
        => setup with { ApiKey = apiKey, BaseUrl = address };

    /// <inheritdoc />
    public IPromptEngine CreateEngine()
        => new CodexEngine(environment.CodexCommand, Folder) { PreferredModels = setup.Models, BaseUrl = setup.BaseUrl, Connectors = setup.Connectors ?? [], Variables = Variables };

    /// <inheritdoc />
    public IProviderAccount? CreateAccount()
        => new CodexAccount(environment.CodexCommand, Folder, !this.IsMachine(), Variables);
}
