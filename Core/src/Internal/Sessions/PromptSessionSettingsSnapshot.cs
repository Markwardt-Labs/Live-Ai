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
    /// Gets a value indicating whether the tools can change the workspace.
    /// </summary>
    public bool IsWorkspaceWriteAllowed { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the AI has a tool to fetch web pages.
    /// </summary>
    public required bool IsWebAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI has a tool to make images, when the environment has an image generation setup.
    /// </summary>
    public required bool IsImageGenerationAllowed { get; init; }

    /// <inheritdoc cref="IPromptSessionConfiguration.IsImageEditingAllowed" />
    public required bool IsImageEditingAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the end of a background task the AI did not hear of starts a turn.
    /// </summary>
    public bool IsTaskFollowUpAllowed { get; init; }

    /// <inheritdoc cref="IPromptSessionConfiguration.StatusInterval" />
    public TimeSpan? StatusInterval { get; init; }

    /// <inheritdoc cref="IPromptSessionConfiguration.IsReceiptConfirmed" />
    public bool IsReceiptConfirmed { get; init; }

    /// <summary>
    /// Gets the function that answers the questions of the AI, or <see langword="null" /> when the AI is offered no tool to ask.
    /// </summary>
    public PromptAsker? Asker { get; init; }

    /// <summary>
    /// Gets the application's own web search, or <see langword="null" /> for the provider's.
    /// </summary>
    public IPromptSearch? Search { get; init; }

    /// <inheritdoc cref="IPromptSessionTransientConfiguration.ImageGeneration" />
    public PromptImageSetup? ImageGeneration { get; init; }

    /// <summary>
    /// Gets the custom instructions, or <see langword="null" /> for none.
    /// </summary>
    public string? Instructions { get; init; }

    /// <summary>
    /// Gets the instructions of the application, or <see langword="null" /> for none.
    /// </summary>
    public string? ApplicationInstructions { get; init; }

    /// <summary>
    /// Gets a value indicating whether the session reports what happens in between.
    /// </summary>
    public bool IsDetailReported { get; init; } = true;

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
    /// Gets the caller's labels.
    /// </summary>
    public IReadOnlyDictionary<string, string> Labels { get; init; } = new PromptLabels([]);

    /// <summary>
    /// Gets how long the session is idle before the process of its tool is ended, or <see langword="null" /> to keep it.
    /// </summary>
    public TimeSpan? IdleRelease { get; init; }

    /// <summary>
    /// Gets the external MCP servers by name.
    /// </summary>
    public required IReadOnlyDictionary<string, PromptMcpServer> McpServers { get; init; }

    /// <summary>
    /// Gets the caller's tools.
    /// </summary>
    public required IReadOnlyList<PromptTool> Tools { get; init; }

    /// <summary>
    /// Puts the settings that are stored or that a tool is started with into the record of a session.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <returns>The record with these settings.</returns>
    public PromptSessionRecord ApplyTo(PromptSessionRecord record)
        => record with { Capability = Model.Capability, Effort = Effort.Effort ?? PromptEffort.High, ModelChoice = Model.Name, ModelVersion = Model.Version, EffortLevel = Effort.Level, IsShellAllowed = IsShellAllowed, IsSystemAccessAllowed = IsSystemAccessAllowed, IsWorkspaceWriteAllowed = IsWorkspaceWriteAllowed, IsWebAllowed = IsWebAllowed, IsImageGenerationAllowed = IsImageGenerationAllowed, IsImageEditingAllowed = IsImageEditingAllowed, IsTaskFollowUpAllowed = IsTaskFollowUpAllowed, StatusInterval = StatusInterval, IsReceiptConfirmed = IsReceiptConfirmed, Instructions = Instructions, ApplicationInstructions = ApplicationInstructions, IsDetailReported = IsDetailReported, Storage = Storage, Delegation = Delegation, Helpers = Helpers, Labels = Labels, IdleRelease = IdleRelease, NativeSearch = IsWebAllowed && Search is null && record.Engine.NativeSearch, McpServers = new Dictionary<string, PromptMcpServer>(McpServers) };

    /// <summary>
    /// Makes the settings for another provider: a model or effort level asked for by name belongs to its own, so the general choice takes its place.
    /// </summary>
    /// <returns>The settings without names.</returns>
    public PromptSessionSettingsSnapshot Generalized()
        => this with { Model = Model.Capability, Effort = Effort.Effort ?? PromptEffort.High };

    /// <summary>
    /// Sets every setting of a new session to what this snapshot holds.
    /// </summary>
    /// <param name="target">The settings to set.</param>
    public void CopyTo(PromptSessionSettings target)
        => target.Apply(ToOptions());

    /// <summary>
    /// Gives the settings as options that set each of them.
    /// </summary>
    /// <returns>The options.</returns>
    public PromptSessionOptions ToOptions()
        => new()
        {
            Model = Model,
            Effort = Effort,
            Instructions = Instructions ?? string.Empty,
            ApplicationInstructions = ApplicationInstructions ?? string.Empty,
            IsDetailReported = IsDetailReported,
            IsShellAllowed = IsShellAllowed,
            IsSystemAccessAllowed = IsSystemAccessAllowed,
            IsWorkspaceWriteAllowed = IsWorkspaceWriteAllowed,
            IsWebAllowed = IsWebAllowed,
            IsImageGenerationAllowed = IsImageGenerationAllowed,
            IsImageEditingAllowed = IsImageEditingAllowed,
            IsTaskFollowUpAllowed = IsTaskFollowUpAllowed,
            StatusInterval = StatusInterval ?? Timeout.InfiniteTimeSpan,
            IsReceiptConfirmed = IsReceiptConfirmed,
            Storage = Storage,
            Delegation = Delegation,
            Helpers = Helpers,
            Labels = Labels,
            IdleRelease = IdleRelease ?? Timeout.InfiniteTimeSpan,
            Tools = Tools,
            McpServers = McpServers,
            Asker = Asker,
            Search = Search,
            ImageGeneration = ImageGeneration
        };
}
