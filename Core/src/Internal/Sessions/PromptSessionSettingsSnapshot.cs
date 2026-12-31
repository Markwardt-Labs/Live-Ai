namespace Markwardt.LiveAi;

/// <summary>
/// The settings of a session at one moment, which a prompt takes when it starts and keeps for its whole run.
/// </summary>
internal sealed record PromptSessionSettingsSnapshot
{
    /// <summary>
    /// Gets which model runs.
    /// </summary>
    public required PromptModelTarget Model { get; init; }

    /// <summary>
    /// Gets how much effort the model puts into each prompt.
    /// </summary>
    public required PromptEffortTarget Effort { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI has a shell tool.
    /// </summary>
    public required bool IsShellAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI's file tools can use any path on the machine and not only the ones inside the workspace.
    /// </summary>
    public required bool IsSystemAccessAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI has a tool to fetch web pages.
    /// </summary>
    public required bool IsWebAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI has a tool to make images, when the environment has an image generation setup.
    /// </summary>
    public required bool IsImageGenerationAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the end of a background task the AI did not hear of starts a turn.
    /// </summary>
    public bool IsTaskFollowUpAllowed { get; init; }

    /// <summary>
    /// Gets the function that answers the questions of the AI, or <see langword="null" /> when the AI is offered no tool to ask.
    /// </summary>
    public PromptAsker? Asker { get; init; }

    /// <summary>
    /// Gets the application's own web search, or <see langword="null" /> for the provider's.
    /// </summary>
    public IPromptSearch? Search { get; init; }

    /// <summary>
    /// Gets the custom instructions, or <see langword="null" /> for none.
    /// </summary>
    public string? Instructions { get; init; }

    /// <summary>
    /// Gets how the session storage and the temporary folder behave.
    /// </summary>
    public required PromptStorageSettings Storage { get; init; }

    /// <summary>
    /// Gets what the AI may hand to helpers.
    /// </summary>
    public PromptDelegation Delegation { get; init; }

    /// <summary>
    /// Gets the helpers the AI can choose by name.
    /// </summary>
    public IReadOnlyList<PromptHelper> Helpers { get; init; } = [];

    /// <summary>
    /// Gets the external MCP servers by name.
    /// </summary>
    public required IReadOnlyDictionary<string, PromptMcpServer> McpServers { get; init; }

    /// <summary>
    /// Gets the caller's tools.
    /// </summary>
    public required IReadOnlyList<PromptTool> Tools { get; init; }

    /// <summary>
    /// Sets every setting to what this snapshot holds, replacing the tools and external servers.
    /// </summary>
    /// <param name="target">The settings to set.</param>
    public void CopyTo(PromptSessionSettings target)
    {
        target.Model = Model;
        target.Effort = Effort;
        target.IsShellAllowed = IsShellAllowed;
        target.IsSystemAccessAllowed = IsSystemAccessAllowed;
        target.IsWebAllowed = IsWebAllowed;
        target.Instructions = Instructions;
        target.Storage = Storage;
        target.Delegation = Delegation;
        target.Helpers = Helpers;
        target.IsImageGenerationAllowed = IsImageGenerationAllowed;
        target.IsTaskFollowUpAllowed = IsTaskFollowUpAllowed;
        target.Asker = Asker;
        target.Search = Search;
        target.McpServers.Clear();
        target.Tools.Clear();

        foreach ((string name, PromptMcpServer server) in McpServers)
        {
            target.McpServers[name] = server;
        }

        foreach (PromptTool tool in Tools)
        {
            target.Tools.Add(tool);
        }
    }
}
