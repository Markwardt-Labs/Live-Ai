namespace Markwardt.LiveAi;

/// <inheritdoc cref="IPromptTools" />
/// <param name="environment">Gets the commands of the tools.</param>
/// <param name="finder">Finds the programs.</param>
/// <param name="installer">Installs them.</param>
internal sealed class PromptTools(Func<PromptEnvironment> environment, IToolFinder finder, IToolInstaller installer) : IPromptTools
{
    /// <inheritdoc />
    public string? Find(PromptProvider provider)
        => finder.Find(provider, Command(provider));

    /// <inheritdoc />
    public async Task<string> Install(PromptProvider provider, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        _ = Command(provider);
        await installer.Install(provider, progress, cancellation);
        return finder.FindInstalled(provider) ?? throw new PromptException(new PromptFailure { Kind = PromptFailureKind.ToolMissing, Message = "The installer succeeded, but the tool is in none of the usual places." });
    }

    private string Command(PromptProvider provider)
        => provider switch
        {
            PromptProvider.Claude => environment().ClaudeCommand,
            PromptProvider.Codex => environment().CodexCommand,
            PromptProvider.Copilot => environment().CopilotCommand,
            PromptProvider.Local => environment().LocalCommand,
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "It is not a provider.")
        };
}
