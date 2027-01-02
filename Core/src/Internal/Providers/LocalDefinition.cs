namespace Markwardt.LiveAi;

/// <inheritdoc cref="IProviderDefinition" />
/// <param name="setup">The setup.</param>
/// <param name="environment">The environment.</param>
/// <param name="servers">Starts the servers the environment has commands for, or <see langword="null" /> to start none.</param>
internal sealed class LocalDefinition(LocalSetup setup, PromptEnvironment environment, ILocalServerHost? servers = null) : IProviderDefinition
{
    /// <inheritdoc />
    public PromptProvider Provider => PromptProvider.Local;

    /// <inheritdoc />
    public IToolVariables Variables { get; } = new OpenCodeVariables { Given = environment.ToolVariables };

    /// <inheritdoc />
    public PromptCapabilityModels? PreferredModels => setup.Models ?? (setup.Model is { } model ? PromptCapabilityModels.All(model) : null);

    /// <inheritdoc />
    public string? ApiKey => null;

    /// <inheritdoc />
    public Uri? Address => null;

    /// <inheritdoc />
    public string? EnvironmentKey => null;

    /// <inheritdoc />
    public Uri? EnvironmentAddress => null;

    /// <inheritdoc />
    public string EngineKey => $"local|{environment.LocalCommand}|{(Server, PreferredModels, setup.Contexts)}|{Variables.Key}|{Line}|{environment.LocalServerStartLimit}";

    /// <inheritdoc />
    public Uri? LocalServer => Server;

    /// <inheritdoc />
    public string Command => environment.LocalCommand;

    /// <inheritdoc />
    public string? Account => null;

    /// <inheritdoc />
    public IReadOnlyList<string> MachineFolders { get; } = [];

    /// <summary>
    /// Gets what starts the server when nothing listens at its address, or <see langword="null" /> when it is not to be started.
    /// </summary>
    internal Func<Func<CancellationToken, Task<bool>>, CancellationToken, Task>? StartServer => servers is not null && Line is { } line ? (answers, cancellation) => servers.Start(Server, line, environment.ToolVariables, answers, environment.LocalServerStartLimit, cancellation) : null;

    // An address is written with or without a slash at its end.
    private string? Line => environment.LocalServerCommands.Where(server => server.Key.ToString().TrimEnd('/') == Server.ToString().TrimEnd('/')).Select(server => server.Value).FirstOrDefault();

    private Uri Server => setup.Server ?? LocalSetup.DefaultServer;

    /// <inheritdoc />
    public void Check()
    {
        if (setup.Model is not null && setup.Models is not null)
        {
            throw PromptException.BadSetup("A setup for local models names either one model for all or one for each capability, not both.");
        }

        if (PreferredModels is null)
        {
            throw PromptException.BadSetup("A setup for local models has to name the model to run.");
        }

        this.CheckAddress(setup.Server);
        this.CheckPreferredModels();
    }

    /// <inheritdoc />
    public PromptSetup With(string? apiKey, Uri? address)
        => setup;

    /// <inheritdoc />
    public IPromptEngine CreateEngine()
        => new OpenCodeEngine(environment.LocalCommand, [Server.ToString()], null, PreferredModels, setup.Contexts, StartServer) { Variables = Variables };

    /// <inheritdoc />
    public IProviderAccount? CreateAccount()
        => null;
}
