namespace Markwardt.LiveAi;

/// <summary>
/// What a session is given when it is created (<see cref="IPrompter.Create" />) or loaded (<see cref="IPrompter.Load" />), or while it is open (<see cref="IPromptSession.Apply" />), all of it or, when something in it is not allowed, nothing. What is <see langword="null" /> is not set: a new session has its default and any other its value. What each of them means is described where it can be read afterwards, in <see cref="IPromptSessionConfiguration" />, which is stored with the session, and for what belongs to the session object in <see cref="IPromptSessionTransientConfiguration" />, which is not.
/// </summary>
public sealed record PromptSessionOptions
{
    /// <summary>
    /// Gets the folder that is the temporary folder of the session (<see cref="IPromptSessionTransientConfiguration.TempFolder" />). It is taken when a session is opened and cannot be applied to one that is open.
    /// </summary>
    public string? TempFolder { get; init; }

    /// <summary>
    /// Gets the folder the session storage moves to when it outgrows memory (<see cref="IPromptSessionTransientConfiguration.SessionStorageFolder" />). It is taken when a session is opened and cannot be applied to one that is open.
    /// </summary>
    public string? SessionStorageFolder { get; init; }

    /// <summary>
    /// Gets which model runs (<see cref="IPromptSessionConfiguration.Model" />).
    /// </summary>
    public PromptModelTarget? Model { get; init; }

    /// <summary>
    /// Gets how much effort the model puts into each prompt (<see cref="IPromptSessionConfiguration.Effort" />).
    /// </summary>
    public PromptEffortTarget? Effort { get; init; }

    /// <summary>
    /// Gets the custom instructions (<see cref="IPromptSessionConfiguration.Instructions" />), where an empty text takes them away.
    /// </summary>
    public string? Instructions { get; init; }

    /// <summary>
    /// Gets whether the AI gets a shell (<see cref="IPromptSessionConfiguration.IsShellAllowed" />).
    /// </summary>
    public bool? IsShellAllowed { get; init; }

    /// <summary>
    /// Gets whether the file tools reach the whole machine (<see cref="IPromptSessionConfiguration.IsSystemAccessAllowed" />).
    /// </summary>
    public bool? IsSystemAccessAllowed { get; init; }

    /// <summary>
    /// Gets whether the tools can change the workspace (<see cref="IPromptSessionConfiguration.IsWorkspaceWriteAllowed" />).
    /// </summary>
    public bool? IsWorkspaceWriteAllowed { get; init; }

    /// <summary>
    /// Gets whether the AI can use the web (<see cref="IPromptSessionConfiguration.IsWebAllowed" />).
    /// </summary>
    public bool? IsWebAllowed { get; init; }

    /// <summary>
    /// Gets whether the AI can make images (<see cref="IPromptSessionConfiguration.IsImageGenerationAllowed" />).
    /// </summary>
    public bool? IsImageGenerationAllowed { get; init; }

    /// <summary>
    /// Gets whether the AI can edit images (<see cref="IPromptSessionConfiguration.IsImageEditingAllowed" />).
    /// </summary>
    public bool? IsImageEditingAllowed { get; init; }

    /// <summary>
    /// Gets whether the end of a background task starts a turn (<see cref="IPromptSessionConfiguration.IsTaskFollowUpAllowed" />).
    /// </summary>
    public bool? IsTaskFollowUpAllowed { get; init; }

    /// <summary>
    /// Gets about how often the AI reports its progress (<see cref="IPromptSessionConfiguration.StatusInterval" />), where <see cref="Timeout.InfiniteTimeSpan" /> turns it off.
    /// </summary>
    public TimeSpan? StatusInterval { get; init; }

    /// <summary>
    /// Gets whether the AI first says what it understood (<see cref="IPromptSessionConfiguration.IsReceiptConfirmed" />).
    /// </summary>
    public bool? IsReceiptConfirmed { get; init; }

    /// <summary>
    /// Gets how the session storage and the temporary folder behave (<see cref="IPromptSessionConfiguration.Storage" />).
    /// </summary>
    public PromptStorageSettings? Storage { get; init; }

    /// <summary>
    /// Gets what the AI may hand to helpers (<see cref="IPromptSessionConfiguration.Delegation" />).
    /// </summary>
    public PromptDelegation? Delegation { get; init; }

    /// <summary>
    /// Gets the helpers the AI can choose by name (<see cref="IPromptSessionConfiguration.Helpers" />), in place of those there are.
    /// </summary>
    public IReadOnlyList<PromptHelper>? Helpers { get; init; }

    /// <summary>
    /// Gets the application's labels (<see cref="IPromptSessionConfiguration.Labels" />), in place of those there are.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Labels { get; init; }

    /// <summary>
    /// Gets how long the session is idle before the process of its tool is ended (<see cref="IPromptSessionConfiguration.IdleRelease" />), where <see cref="Timeout.InfiniteTimeSpan" /> turns it off.
    /// </summary>
    public TimeSpan? IdleRelease { get; init; }

    /// <summary>
    /// Gets the functions the AI can call (<see cref="IPromptSessionTransientConfiguration.Tools" />), in place of those there are.
    /// </summary>
    public IReadOnlyList<PromptTool>? Tools { get; init; }

    /// <summary>
    /// Gets the external MCP servers by name (<see cref="IPromptSessionTransientConfiguration.McpServers" />), in place of those there are.
    /// </summary>
    public IReadOnlyDictionary<string, PromptMcpServer>? McpServers { get; init; }

    /// <summary>
    /// Gets what answers the questions of the AI (<see cref="IPromptSessionTransientConfiguration.Asker" />).
    /// </summary>
    public PromptAsker? Asker { get; init; }

    /// <summary>
    /// Gets the application's own web search (<see cref="IPromptSessionTransientConfiguration.Search" />).
    /// </summary>
    public IPromptSearch? Search { get; init; }

    /// <summary>
    /// Gets the image generation setup of the session (<see cref="IPromptSessionTransientConfiguration.ImageGeneration" />).
    /// </summary>
    public PromptImageSetup? ImageGeneration { get; init; }

    /// <summary>
    /// Gets the instructions of the application's own (<see cref="IPromptSessionTransientConfiguration.ApplicationInstructions" />), where an empty text takes them away.
    /// </summary>
    public string? ApplicationInstructions { get; init; }

    /// <summary>
    /// Gets whether the session reports what happens in between (<see cref="IPromptSessionTransientConfiguration.IsDetailReported" />).
    /// </summary>
    public bool? IsDetailReported { get; init; }
}
