namespace Markwardt.LiveAi;

/// <inheritdoc cref="IProviderDefinition" />
/// <param name="setup">The setup.</param>
/// <param name="environment">The environment.</param>
internal sealed class CopilotDefinition(CopilotSetup setup, PromptEnvironment environment) : IProviderDefinition
{
    /// <inheritdoc />
    public PromptProvider Provider => PromptProvider.Copilot;

    /// <inheritdoc />
    public IToolVariables Variables { get; } = new CopilotVariables { Given = environment.ToolVariables };

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels => setup.Models;

    /// <inheritdoc />
    public string? ApiKey => setup.ApiKey;

    /// <inheritdoc />
    public Uri? Address => null;

    /// <inheritdoc />
    public string? EnvironmentKey => setup.Account is null ? environment.CopilotApiKey : null;

    /// <inheritdoc />
    public Uri? EnvironmentAddress => null;

    /// <inheritdoc />
    public string EngineKey => $"copilot|{environment.CopilotCommand}|{Folder}|{setup.Models}|{!this.IsMachine()}|{Variables.Key}";

    /// <inheritdoc />
    public string Command => environment.CopilotCommand;

    /// <inheritdoc />
    public string? Account => setup.Account;

    /// <inheritdoc />
    public IReadOnlyList<string> MachineFolders { get; } = [.. ((string?[])[environment.CopilotConfigFolder, Environment.GetEnvironmentVariable("COPILOT_HOME"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot")]).OfType<string>().Where(folder => folder.Length > 0)];

    private string? Folder => setup.Account ?? environment.CopilotConfigFolder;

    /// <inheritdoc />
    public void Check()
    {
        this.CheckPreferredModels();
        this.CheckKey();
        this.CheckAccount();
    }

    /// <inheritdoc />
    public PromptSetup With(string? apiKey, Uri? address)
        => setup with { ApiKey = apiKey };

    /// <inheritdoc />
    public IPromptEngine CreateEngine()
        => new CopilotEngine(environment.CopilotCommand, Folder) { IsNamedAccount = !this.IsMachine(), PreferredModels = setup.Models, Variables = Variables };

    /// <inheritdoc />
    public IProviderAccount? CreateAccount()
        => new CopilotAccount(environment.CopilotCommand, Folder, !this.IsMachine(), Variables);
}
