namespace Markwardt.LiveAi;

/// <summary>
/// Which provider a user chose and how it is set up, for an application to show, store and make sessions from. What was entered for the providers that are not chosen is kept, so that going back to one finds it again. It is written as plain JSON, with the API keys in it, so store it where a key can be.
/// </summary>
public sealed record PromptProviderChoice
{
    /// <summary>
    /// Gets the provider that is chosen.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<PromptProvider>))]
    public PromptProvider Provider { get; init; }

    /// <summary>
    /// Gets what is set for Claude Code.
    /// </summary>
    public PromptProviderFields Claude { get; init; } = new();

    /// <summary>
    /// Gets what is set for Codex.
    /// </summary>
    public PromptProviderFields Codex { get; init; } = new();

    /// <summary>
    /// Gets what is set for GitHub Copilot, which takes no address.
    /// </summary>
    public PromptProviderFields Copilot { get; init; } = new();

    /// <summary>
    /// Gets what is set for local models, which take the address of the server and the name of the model to run, and no account or key.
    /// </summary>
    public PromptProviderFields Local { get; init; } = new();

    /// <summary>
    /// Gets what is set for the provider that is chosen.
    /// </summary>
    [JsonIgnore]
    public PromptProviderFields Current => For(Provider);

    /// <summary>
    /// Gets what is set for a provider.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>The fields.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="provider" /> is not a defined value.</exception>
    public PromptProviderFields For(PromptProvider provider)
        => provider switch
        {
            PromptProvider.Claude => Claude,
            PromptProvider.Codex => Codex,
            PromptProvider.Copilot => Copilot,
            PromptProvider.Local => Local,
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "The provider is not a defined value.")
        };

    /// <summary>
    /// Sets what a provider is set up with, and leaves the others and the choice as they are.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <param name="fields">What it is set up with.</param>
    /// <returns>The changed choice.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="provider" /> is not a defined value.</exception>
    public PromptProviderChoice With(PromptProvider provider, PromptProviderFields fields)
        => provider switch
        {
            PromptProvider.Claude => this with { Claude = fields },
            PromptProvider.Codex => this with { Codex = fields },
            PromptProvider.Copilot => this with { Copilot = fields },
            PromptProvider.Local => this with { Local = fields },
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "The provider is not a defined value.")
        };

    /// <summary>
    /// Makes the setup of the provider that is chosen, for <see cref="IPrompter.Create" />, <see cref="IPromptSession.Switch" /> and everything else that takes one. A field that is blank counts as not set.
    /// </summary>
    /// <param name="workspacePath">The folder the session works in (<see cref="PromptSetup.WorkspacePath" />), or <see langword="null" /> for none.</param>
    /// <returns>The setup.</returns>
    public PromptSetup ToSetup(string? workspacePath = null)
    {
        PromptProviderFields fields = Current;
        string? account = Given(fields.Account);
        string? key = Given(fields.ApiKey);

        return Provider switch
        {
            PromptProvider.Claude => new ClaudeSetup { WorkspacePath = workspacePath, Account = account, ApiKey = key, BaseUrl = fields.Address },
            PromptProvider.Codex => new CodexSetup { WorkspacePath = workspacePath, Account = account, ApiKey = key, BaseUrl = fields.Address },
            PromptProvider.Copilot => new CopilotSetup { WorkspacePath = workspacePath, Account = account, ApiKey = key },
            _ => new LocalSetup { WorkspacePath = workspacePath, Server = fields.Address, Model = fields.Model?.Name }
        };
    }

    /// <summary>
    /// Makes the options of a session with the model and effort of the provider that is chosen. The model of a local server is in its setup.
    /// </summary>
    /// <returns>The options, to which others can be added.</returns>
    public PromptSessionOptions ToOptions()
        => new() { Model = Provider == PromptProvider.Local ? null : Current.Model, Effort = Current.Effort };

    private string? Given(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text;
}
