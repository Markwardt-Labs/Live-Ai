namespace Markwardt.LiveAi;

/// <summary>
/// What the library stores about a session: what connects its identifier to the conversation the engine's tool keeps, and the model the conversation last ran on with the values of its settings. Everything else about a session is the caller's to set again whenever the session is opened.
/// </summary>
internal sealed record PromptSessionLink
{
    private readonly PromptHelperList helpers = new([]);

    private readonly PromptStoredList<PromptSegment> earlier = new([]);

    private readonly PromptStoredList<PromptSegment> retired = new([]);

    private readonly PromptStoredList<PromptStoredTask> tasks = new([]);

    private readonly PromptLabels labels = new([]);

    /// <summary>
    /// Gets the version of the layout of the stored file, which the store writes as the current one every time and checks when it reads (see <see cref="IPromptSessionMigration" />).
    /// </summary>
    public int Version { get; init; }

    /// <summary>
    /// Gets the identifier the library gave the session.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets when the session was last loaded. It starts as the time the session was created (or branched) and is set again each time it is loaded. A file stored before the library recorded the time gets the time it was last written.
    /// </summary>
    public required DateTimeOffset LastLoaded { get; init; }

    /// <summary>
    /// Gets when a prompt last ran, or <see langword="null" /> when none has. While the session is open it can be an hour behind, as it is not worth a write for each prompt. A file with an older layout gets the time it was last written.
    /// </summary>
    public DateTimeOffset? LastPrompted { get; init; }

    /// <summary>
    /// Gets the caller's labels.
    /// </summary>
    public IReadOnlyDictionary<string, string> Labels { get => labels; init => labels = new PromptLabels(value ?? new Dictionary<string, string>()); }

    /// <summary>
    /// Gets how long the session is idle before the process of its tool is ended, or <see langword="null" /> to keep it.
    /// </summary>
    public TimeSpan? IdleRelease { get; init; }

    /// <summary>
    /// Gets which provider the session runs on, stored as <c>claude</c>, <c>codex</c> or <c>local</c>, which says whose identifier <see cref="AiSessionId" /> is.
    /// </summary>
    public required PromptProvider Provider { get; init; }

    /// <summary>
    /// Gets the full path of the folder the tools run in: an empty one the library made for the session, or the workspace folder the caller gave. The tools keep their conversations by it, so it stays the same for the life of the session.
    /// </summary>
    public required string WorkingFolder { get; init; }

    /// <summary>
    /// Gets the identifier of the engine's own session, or <see langword="null" /> until the engine has reported one.
    /// </summary>
    public string? AiSessionId { get; init; }

    /// <summary>
    /// Gets the full path of the folder on disk that is the session's workspace, which is also the folder the tools run in, or <see langword="null" /> when the library made the folder for the session (the working folder), which is then deleted with the session or when it moves.
    /// </summary>
    public string? WorkspacePath { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI's file tools can use any path on the machine and not only the ones inside the folder of <see cref="WorkspacePath" />.
    /// </summary>
    public bool IsSystemAccessAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the tools can change the workspace, as they could in a session stored before this was.
    /// </summary>
    public bool IsWorkspaceWriteAllowed { get; init; } = true;

    /// <summary>
    /// Gets the identifier of the engine's session that this session branches from, until the engine has made the branch's own session at the first prompt and reported its identifier.
    /// </summary>
    public string? ForkedFrom { get; init; }

    /// <summary>
    /// Gets the message of <see cref="ForkedFrom" /> the branch continues from, or <see langword="null" /> to continue from its end.
    /// </summary>
    public string? ForkedAt { get; init; }

    /// <summary>
    /// Gets the setup the session was created with, which says which tool runs it and holds what it named (the API key if it had one, and for local models the server and models), so that loading it needs only its identifier. It is stored under the name <c>options</c>. A session stored without it cannot be loaded.
    /// </summary>
    [JsonPropertyName("options")]
    public PromptSetup? Setup { get; init; }

    /// <inheritdoc cref="PromptSegment.FromEnvironment" />
    public PromptEnvironmentParts FromEnvironment { get; init; }

    /// <summary>
    /// Gets a value indicating whether the library made the session for one piece of work, such as a fork for a request or a helper. It is not listed, and is removed when the program that made it ended before doing so.
    /// </summary>
    public bool IsTemporary { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI has a shell tool.
    /// </summary>
    public bool IsShellAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI can use the web.
    /// </summary>
    public bool IsWebAllowed { get; init; }

    /// <summary>
    /// Gets the custom instructions for the AI, or <see langword="null" /> for none.
    /// </summary>
    public string? Instructions { get; init; }

    /// <summary>
    /// Gets how the session storage and the temporary folder of the session behave.
    /// </summary>
    public PromptStorageSettings Storage { get; init; } = new();

    /// <summary>
    /// Gets what the AI may hand to helpers.
    /// </summary>
    public PromptDelegation Delegation { get; init; }

    /// <summary>
    /// Gets the helpers the AI can choose by name, whose setups hold what their providers need of them (the API key too).
    /// </summary>
    public IReadOnlyList<PromptHelper> Helpers { get => helpers; init => helpers = new PromptHelperList(value ?? []); }

    /// <summary>
    /// Gets a value indicating whether the AI can make images with the image generation of the environment.
    /// </summary>
    public bool IsImageGenerationAllowed { get; init; }

    /// <inheritdoc cref="IPromptSessionConfiguration.IsImageEditingAllowed" />
    public bool IsImageEditingAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the end of a background task the AI did not hear of starts a turn.
    /// </summary>
    public bool IsTaskFollowUpAllowed { get; init; }

    /// <summary>
    /// Gets about how often the AI is asked to report its progress, or <see langword="null" /> for not at all.
    /// </summary>
    public TimeSpan? StatusInterval { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI is asked to say what it understood before it starts.
    /// </summary>
    public bool IsReceiptConfirmed { get; init; }

    /// <summary>
    /// Gets the background tasks that run, and those the AI is yet to be told are gone.
    /// </summary>
    public IReadOnlyList<PromptStoredTask> Tasks { get => tasks; init => tasks = new PromptStoredList<PromptStoredTask>(value ?? []); }

    /// <summary>
    /// Gets why the library ended the latest work itself, which the AI is yet to be told, or <see langword="null" />.
    /// </summary>
    public string? EndedBecause { get; init; }

    /// <summary>
    /// Gets the work that runs, or that ran when the session was last closed or its application ended, or <see langword="null" /> when the latest work has ended.
    /// </summary>
    public PromptUnfinishedWork? Unfinished { get; init; }

    /// <summary>
    /// Gets how capable the model of the session is. The model itself is chosen again from it when a prompt starts.
    /// </summary>
    public PromptCapability Capability { get; init; } = PromptCapability.Balanced;

    /// <summary>
    /// Gets how much effort the model puts into each prompt.
    /// </summary>
    public PromptEffort Effort { get; init; } = PromptEffort.High;

    /// <summary>
    /// Gets the model asked for by name, or <see langword="null" /> to choose by capability.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// Gets the version of the model to stay on, or <see langword="null" /> for the latest.
    /// </summary>
    public string? ModelVersion { get; init; }

    /// <summary>
    /// Gets the effort level asked for by name, or <see langword="null" /> to go by the effort.
    /// </summary>
    public string? EffortLevel { get; init; }

    /// <summary>
    /// Gets the name of the model that last ran as its latest version, or <see langword="null" />.
    /// </summary>
    public string? RanModel { get; init; }

    /// <summary>
    /// Gets the version of <see cref="RanModel" /> that ran.
    /// </summary>
    public string? RanVersion { get; init; }

    /// <summary>
    /// Gets the segments before the current one, oldest first. The current one is described by <see cref="Provider" />, <see cref="Setup" />, <see cref="FromEnvironment" />, <see cref="AiSessionId" />, <see cref="ForkedFrom" />, <see cref="ForkedAt" />, <see cref="Handover" />, <see cref="Since" /> and <see cref="Received" />.
    /// </summary>
    public IReadOnlyList<PromptSegment> Earlier { get => earlier; init => earlier = new PromptStoredList<PromptSegment>(value ?? []); }

    /// <summary>
    /// Gets the conversations the session no longer holds, after a rewind, which are deleted with it.
    /// </summary>
    public IReadOnlyList<PromptSegment> Retired { get => retired; init => retired = new PromptStoredList<PromptSegment>(value ?? []); }

    /// <inheritdoc cref="PromptSegment.Handover" />
    public string? Handover { get; init; }

    /// <inheritdoc cref="PromptSegment.Since" />
    public int Since { get; init; }

    /// <inheritdoc cref="PromptSegment.Received" />
    public bool Received { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the session was ever moved to another provider, which is when its conversations hold handovers.
    /// </summary>
    public bool IsMoved { get; init; }

    /// <summary>
    /// Gets the current segment.
    /// </summary>
    [JsonIgnore]
    public PromptSegment Current => new() { Provider = Provider, Setup = Setup, FromEnvironment = FromEnvironment, AiSessionId = AiSessionId, ForkedFrom = ForkedFrom, ForkedAt = ForkedAt, Handover = Handover, Since = Since, Received = Received };

    /// <summary>
    /// Gets every segment of the session, oldest first, the current one last.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<PromptSegment> Segments => [.. Earlier, Current];

    /// <summary>
    /// Puts what options set into the part of them that is stored.
    /// </summary>
    /// <param name="options">The options, which were checked, or <see langword="null" /> for none.</param>
    /// <returns>The link with them.</returns>
    public PromptSessionLink With(PromptSessionOptions? options)
        => options is null ? this : this with
        {
            Capability = options.Model?.Capability ?? Capability,
            Model = options.Model is { } model ? model.Name : Model,
            ModelVersion = options.Model is { } versioned ? versioned.Version : ModelVersion,
            Effort = options.Effort is { } effort ? effort.Effort ?? PromptEffort.High : Effort,
            EffortLevel = options.Effort is { } leveled ? leveled.Level : EffortLevel,
            Instructions = options.Instructions is { } instructions ? string.IsNullOrWhiteSpace(instructions) ? null : instructions : Instructions,
            IsShellAllowed = options.IsShellAllowed ?? IsShellAllowed,
            IsSystemAccessAllowed = options.IsSystemAccessAllowed ?? IsSystemAccessAllowed,
            IsWorkspaceWriteAllowed = options.IsWorkspaceWriteAllowed ?? IsWorkspaceWriteAllowed,
            IsWebAllowed = options.IsWebAllowed ?? IsWebAllowed,
            IsImageGenerationAllowed = options.IsImageGenerationAllowed ?? IsImageGenerationAllowed,
            IsImageEditingAllowed = options.IsImageEditingAllowed ?? IsImageEditingAllowed,
            IsTaskFollowUpAllowed = options.IsTaskFollowUpAllowed ?? IsTaskFollowUpAllowed,
            StatusInterval = options.StatusInterval is { } status ? status.Limit : StatusInterval,
            IsReceiptConfirmed = options.IsReceiptConfirmed ?? IsReceiptConfirmed,
            Storage = options.Storage ?? Storage,
            Delegation = options.Delegation ?? Delegation,
            Helpers = options.Helpers ?? Helpers,
            Labels = options.Labels ?? Labels,
            IdleRelease = options.IdleRelease is { } idle ? idle.Limit : IdleRelease
        };

    /// <summary>
    /// Gives what is listed of the session.
    /// </summary>
    /// <returns>The description.</returns>
    public PromptSessionInfo ToInfo()
        => new() { Id = Id.ToString("N"), Provider = Provider, Account = Setup?.AccountFolder, LastLoaded = LastLoaded, LastUsed = LastPrompted > LastLoaded ? LastPrompted.Value : LastLoaded, WorkspacePath = WorkingFolder, Labels = Labels };

    /// <summary>
    /// Gives all that a caller can know of the stored session.
    /// </summary>
    /// <returns>The details.</returns>
    public PromptSessionDetails ToDetails()
        => new()
        {
            Info = ToInfo(),
            Setup = Setup is { } setup ? setup with { WorkspacePath = WorkspacePath } : null,
            Options = new PromptSessionOptions
            {
                Model = string.IsNullOrWhiteSpace(Model) ? Capability : PromptModelTarget.Named(Model, ModelVersion, Capability),
                Effort = string.IsNullOrWhiteSpace(EffortLevel) ? Effort : PromptEffortTarget.Named(EffortLevel),
                Instructions = Instructions ?? string.Empty,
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
                IdleRelease = IdleRelease ?? Timeout.InfiniteTimeSpan
            }
        };

    /// <summary>
    /// Makes the in-memory description of a session that was just opened: its link, and the settings every session starts with.
    /// </summary>
    /// <param name="engine">The command line tool the session runs on.</param>
    /// <returns>The record, with the stored model as one the tool could not be asked about, and no instructions or servers.</returns>
    public PromptSessionRecord ToRecord(IPromptEngine engine)
        => new()
        {
            Id = Id,
            LastLoaded = LastLoaded,
            LastPrompted = LastPrompted,
            Labels = Labels,
            IdleRelease = IdleRelease,
            Engine = engine,
            Setup = Setup,
            FromEnvironment = FromEnvironment,
            IsTemporary = IsTemporary,
            Capability = Capability,
            Effort = Effort,
            ModelChoice = Model,
            ModelVersion = ModelVersion,
            EffortLevel = EffortLevel,
            RanModel = RanModel,
            RanVersion = RanVersion,
            IsShellAllowed = IsShellAllowed,
            IsWebAllowed = IsWebAllowed,
            Instructions = Instructions,
            Storage = Storage,
            Delegation = Delegation,
            Helpers = Helpers,
            IsImageGenerationAllowed = IsImageGenerationAllowed,
            IsImageEditingAllowed = IsImageEditingAllowed,
            IsTaskFollowUpAllowed = IsTaskFollowUpAllowed,
            StatusInterval = StatusInterval,
            IsReceiptConfirmed = IsReceiptConfirmed,
            Tasks = Tasks,
            EndedBecause = EndedBecause,
            Unfinished = Unfinished,
            WorkingFolder = WorkingFolder,
            WorkspacePath = WorkspacePath,
            IsSystemAccessAllowed = IsSystemAccessAllowed,
            IsWorkspaceWriteAllowed = IsWorkspaceWriteAllowed,
            AiSessionId = AiSessionId,
            ForkedFrom = ForkedFrom,
            ForkedAt = ForkedAt,
            Earlier = Earlier,
            Retired = Retired,
            Handover = Handover,
            Since = Since,
            Received = Received,
            IsMoved = IsMoved
        };
}
