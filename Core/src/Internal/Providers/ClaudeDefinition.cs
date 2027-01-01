namespace Markwardt.LiveAi;

/// <inheritdoc cref="IProviderDefinition" />
/// <param name="setup">The setup.</param>
/// <param name="environment">The environment.</param>
internal sealed class ClaudeDefinition(ClaudeSetup setup, PromptEnvironment environment) : IProviderDefinition
{
    /// <inheritdoc />
    public PromptProvider Provider => PromptProvider.Claude;

    /// <inheritdoc />
    /// <remarks>The variables that sign in to a subscription are only for the machine's own sign-in, as they would take the place of that of an account.</remarks>
    public IToolVariables Variables { get; } = setup.Account is null ? new ClaudeVariables { Given = environment.ToolVariables } : new ToolVariables([.. new ClaudeVariables().Names, "CLAUDE_CODE_OAUTH_TOKEN", "CLAUDE_CODE_OAUTH_REFRESH_TOKEN", "CLAUDE_CODE_OAUTH_SCOPES", "CLAUDE_CODE_OAUTH_TOKEN_FILE_DESCRIPTOR"]) { Given = environment.ToolVariables };

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels => setup.Models;

    /// <inheritdoc />
    public string? ApiKey => setup.ApiKey;

    /// <inheritdoc />
    public Uri? Address => setup.BaseUrl;

    /// <inheritdoc />
    public string? EnvironmentKey => setup.Account is null ? environment.ClaudeApiKey : null;

    /// <inheritdoc />
    public Uri? EnvironmentAddress => setup.Account is null ? environment.ClaudeBaseUrl : null;

    /// <inheritdoc />
    public string EngineKey => $"claude|{environment.ClaudeCommand}|{Folder}|{setup.Models}|{setup.BaseUrl}|{string.Join('\n', setup.Connectors ?? [])}|{Variables.Key}";

    /// <inheritdoc />
    public string Command => environment.ClaudeCommand;

    /// <inheritdoc />
    public string? Account => setup.Account;

    /// <inheritdoc />
    public IReadOnlyList<string> MachineFolders { get; } = [.. ((string?[])[environment.ClaudeConfigFolder, Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")]).OfType<string>().Where(folder => folder.Length > 0)];

    private string? Folder => setup.Account ?? environment.ClaudeConfigFolder;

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
        => new ClaudeEngine(environment.ClaudeCommand, Folder) { PreferredModels = setup.Models, BaseUrl = setup.BaseUrl, Connectors = setup.Connectors ?? [], Variables = Variables };

    /// <inheritdoc />
    public IProviderAccount? CreateAccount()
        => new ClaudeAccount(environment.ClaudeCommand, Folder, Variables);
}
