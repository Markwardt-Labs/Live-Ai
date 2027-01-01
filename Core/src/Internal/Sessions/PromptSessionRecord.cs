namespace Markwardt.LiveAi;

/// <summary>
/// What a session is as a tool is started for it: the link to the engine's conversation, which is stored, and the settings the tool is started with, which are not.
/// </summary>
internal sealed record PromptSessionRecord
{
    /// <summary>
    /// Gets the identifier the library gave the session.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the command line tool the session runs on.
    /// </summary>
    public required IPromptEngine Engine { get; init; }

    /// <summary>
    /// Gets how capable the model is, which is stored.
    /// </summary>
    public PromptCapability Capability { get; init; } = PromptCapability.Balanced;

    /// <summary>
    /// Gets how much effort the model puts into each prompt, which is stored.
    /// </summary>
    public PromptEffort Effort { get; init; } = PromptEffort.High;

    /// <summary>
    /// Gets the model asked for by name, or <see langword="null" /> to choose by capability, which is stored.
    /// </summary>
    public string? ModelChoice { get; init; }

    /// <summary>
    /// Gets the version of the model to stay on, or <see langword="null" /> for the latest, which is stored.
    /// </summary>
    public string? ModelVersion { get; init; }

    /// <summary>
    /// Gets the effort level asked for by name, or <see langword="null" /> to go by the effort, which is stored.
    /// </summary>
    public string? EffortLevel { get; init; }

    /// <summary>
    /// Gets the name of the model that last ran as the latest version of it, or <see langword="null" />, which is stored so that a newer version can be told of.
    /// </summary>
    public string? RanModel { get; init; }

    /// <summary>
    /// Gets the version of <see cref="RanModel" /> that ran, which is stored.
    /// </summary>
    public string? RanVersion { get; init; }

    /// <summary>
    /// Gets the model the last prompt ran on, or <see langword="null" /> until a prompt has started. It is not stored.
    /// </summary>
    public PromptModel? Model { get; init; }

    /// <summary>
    /// Gets the values of the chosen model's settings, which are not stored.
    /// </summary>
    public IReadOnlyDictionary<string, string> ModelSettings { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Gets a value indicating whether the tool may use its own web search, which is when the session enables search and the engine has one.
    /// </summary>
    public bool NativeSearch { get; init; }

    /// <summary>
    /// Gets the custom instructions for the AI, or <see langword="null" /> for none.
    /// </summary>
    public string? Instructions { get; init; }

    /// <summary>
    /// Gets the instructions of the application, or <see langword="null" /> for none. They are not stored.
    /// </summary>
    public string? ApplicationInstructions { get; init; }

    /// <summary>
    /// Gets a value indicating whether the session reports what happens in between, which is not stored.
    /// </summary>
    public bool IsDetailReported { get; init; } = true;

    /// <summary>
    /// Gets the instructions of the application and of the user as the AI is told them, with what the library asks for the settings that are on, or <see langword="null" /> when there are none.
    /// </summary>
    public string? AllInstructions => string.Join("\n\n", new[]
    {
        string.IsNullOrWhiteSpace(ApplicationInstructions) ? null : $"Instructions from the application:\n{ApplicationInstructions}",
        string.IsNullOrWhiteSpace(Instructions) ? null : $"Instructions from the user:\n{Instructions}",
        IsReceiptConfirmed ? "Before you start on a request, first write a message of a sentence or two that says what you understand you are asked to do, then start without waiting for an answer to it." : null,
        StatusInterval is { } every ? $"While you work, write a short message about every {(every.Ticks % TimeSpan.TicksPerMinute == 0 ? $"{every.Ticks / TimeSpan.TicksPerMinute} minute(s)" : $"{Math.Ceiling(every.TotalSeconds).ToString(CultureInfo.InvariantCulture)} second(s)")} that says what you have done and what comes next, then carry on." : null,
        IsReceiptConfirmed || StatusInterval is not null ? "Such messages are ordinary ones: keep them out of an answer that has to follow a schema, and out of files." : null
    }.OfType<string>()) is { Length: > 0 } all ? all : null;

    /// <summary>
    /// Gets how the session storage and the temporary folder of the session behave, which is stored.
    /// </summary>
    public PromptStorageSettings Storage { get; init; } = new();

    /// <summary>
    /// Gets what the AI may hand to helpers, which is stored.
    /// </summary>
    public PromptDelegation Delegation { get; init; }

    /// <summary>
    /// Gets the helpers the AI can choose by name, which are stored.
    /// </summary>
    public IReadOnlyList<PromptHelper> Helpers { get; init; } = [];

    /// <summary>
    /// Gets the setup the session was created with, which is stored.
    /// </summary>
    public PromptSetup? Setup { get; init; }

    /// <inheritdoc cref="PromptSessionLink.FromEnvironment" />
    public PromptEnvironmentParts FromEnvironment { get; init; }

    /// <inheritdoc cref="PromptSessionLink.IsTemporary" />
    public bool IsTemporary { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI has a shell tool, which is stored.
    /// </summary>
    public bool IsShellAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI can use the web, which is stored.
    /// </summary>
    public bool IsWebAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI can make images, which is stored.
    /// </summary>
    public bool IsImageGenerationAllowed { get; init; }

    /// <inheritdoc cref="IPromptSessionConfiguration.IsImageEditingAllowed" />
    public bool IsImageEditingAllowed { get; init; }

    /// <inheritdoc cref="PromptSessionLink.IsTaskFollowUpAllowed" />
    public bool IsTaskFollowUpAllowed { get; init; }

    /// <inheritdoc cref="PromptSessionLink.StatusInterval" />
    public TimeSpan? StatusInterval { get; init; }

    /// <inheritdoc cref="PromptSessionLink.IsReceiptConfirmed" />
    public bool IsReceiptConfirmed { get; init; }

    /// <inheritdoc cref="PromptSessionLink.Tasks" />
    public IReadOnlyList<PromptStoredTask> Tasks { get; init; } = [];

    /// <inheritdoc cref="PromptSessionLink.EndedBecause" />
    public string? EndedBecause { get; init; }

    /// <inheritdoc cref="PromptSessionLink.Unfinished" />
    public PromptUnfinishedWork? Unfinished { get; init; }

    /// <summary>
    /// Gets the external MCP servers, by name.
    /// </summary>
    public IReadOnlyDictionary<string, PromptMcpServer> McpServers { get; init; } = new Dictionary<string, PromptMcpServer>();

    /// <summary>
    /// Gets the identifier of the engine's session that this session branches from, until the engine has made the branch's own session at the first prompt and reported its identifier.
    /// </summary>
    public string? ForkedFrom { get; init; }

    /// <summary>
    /// Gets the message of <see cref="ForkedFrom" /> the branch continues from, or <see langword="null" /> to continue from its end.
    /// </summary>
    public string? ForkedAt { get; init; }

    /// <summary>
    /// Gets the full path of the folder the tools run in: an empty one the library made for the session, or the workspace folder the caller gave.
    /// </summary>
    public required string WorkingFolder { get; init; }

    /// <summary>
    /// Gets the identifier of the engine's own session, or <see langword="null" /> until the engine has reported one.
    /// </summary>
    public string? AiSessionId { get; init; }

    /// <summary>
    /// Gets the full path of the folder on disk that is the session's workspace and the folder the tools run in, or <see langword="null" /> when the library made the folder for the session (the working folder).
    /// </summary>
    public string? WorkspacePath { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI's file tools can use any path on the machine and not only the ones inside the folder of <see cref="WorkspacePath" />.
    /// </summary>
    public bool IsSystemAccessAllowed { get; init; }

    /// <inheritdoc cref="PromptSessionLink.IsWorkspaceWriteAllowed" />
    public bool IsWorkspaceWriteAllowed { get; init; } = true;

    /// <inheritdoc cref="PromptSessionLink.Earlier" />
    public IReadOnlyList<PromptSegment> Earlier { get; init; } = [];

    /// <inheritdoc cref="PromptSessionLink.Retired" />
    public IReadOnlyList<PromptSegment> Retired { get; init; } = [];

    /// <inheritdoc cref="PromptSegment.Handover" />
    public string? Handover { get; init; }

    /// <inheritdoc cref="PromptSegment.Since" />
    public int Since { get; init; }

    /// <inheritdoc cref="PromptSegment.Received" />
    public bool Received { get; init; } = true;

    /// <inheritdoc cref="PromptSessionLink.IsMoved" />
    public bool IsMoved { get; init; }

    /// <summary>
    /// Gets when the session was last loaded, which is stored again with every write of its link.
    /// </summary>
    public required DateTimeOffset LastLoaded { get; init; }

    /// <inheritdoc cref="PromptSessionLink.LastPrompted" />
    public DateTimeOffset? LastPrompted { get; init; }

    /// <inheritdoc cref="PromptSessionLink.Labels" />
    public IReadOnlyDictionary<string, string> Labels { get; init; } = new PromptLabels([]);

    /// <inheritdoc cref="PromptSessionLink.IdleRelease" />
    public TimeSpan? IdleRelease { get; init; }

    /// <summary>
    /// Tells whether a process started for this record can also serve another: whether everything that is given to the tool when it starts is the same.
    /// </summary>
    /// <param name="other">The record to compare with.</param>
    /// <returns>Whether the process can be kept.</returns>
    public bool SameProcess(PromptSessionRecord other)
        => AllInstructions == other.AllInstructions && IsDetailReported == other.IsDetailReported && NativeSearch == other.NativeSearch && (!IsShellAllowed && !IsSystemAccessAllowed) == (!other.IsShellAllowed && !other.IsSystemAccessAllowed) && McpServers.Count == other.McpServers.Count && McpServers.All(server => other.McpServers.TryGetValue(server.Key, out PromptMcpServer? same) && same.Equals(server.Value)) && (!Engine.StartsWithModel || SameModel(other));

    /// <summary>
    /// Tells whether the other record runs the same model with the same settings.
    /// </summary>
    /// <param name="other">The record to compare with.</param>
    /// <returns>Whether the model and the values of its settings are the same.</returns>
    public bool SameModel(PromptSessionRecord other)
        => Model?.Id == other.Model?.Id && ModelSettings.Count == other.ModelSettings.Count && ModelSettings.All(setting => other.ModelSettings.TryGetValue(setting.Key, out string? same) && same == setting.Value);

    /// <summary>
    /// Compares what is stored: the link.
    /// </summary>
    /// <param name="other">The record to compare with.</param>
    /// <returns>Whether what is stored is the same.</returns>
    public bool SameStored(PromptSessionRecord other)
        => ToLink() == other.ToLink();

    /// <summary>
    /// Takes the part that is stored.
    /// </summary>
    /// <returns>The link.</returns>
    public PromptSessionLink ToLink()
        => new() { Id = Id, LastLoaded = LastLoaded, LastPrompted = LastPrompted, Labels = Labels, IdleRelease = IdleRelease, Provider = Engine.Provider, WorkingFolder = WorkingFolder, WorkspacePath = WorkspacePath, IsSystemAccessAllowed = IsSystemAccessAllowed, IsWorkspaceWriteAllowed = IsWorkspaceWriteAllowed, AiSessionId = AiSessionId, ForkedFrom = ForkedFrom, ForkedAt = ForkedAt, Setup = Setup, FromEnvironment = FromEnvironment, IsTemporary = IsTemporary, Capability = Capability, Effort = Effort, IsShellAllowed = IsShellAllowed, IsWebAllowed = IsWebAllowed, Instructions = Instructions, Storage = Storage, Delegation = Delegation, Helpers = Helpers, IsImageGenerationAllowed = IsImageGenerationAllowed, IsImageEditingAllowed = IsImageEditingAllowed, Model = ModelChoice, ModelVersion = ModelVersion, EffortLevel = EffortLevel, RanModel = RanModel, RanVersion = RanVersion, Earlier = Earlier, Retired = Retired, Handover = Handover, Since = Since, Received = Received, IsMoved = IsMoved, IsTaskFollowUpAllowed = IsTaskFollowUpAllowed, StatusInterval = StatusInterval, IsReceiptConfirmed = IsReceiptConfirmed, Tasks = Tasks, EndedBecause = EndedBecause, Unfinished = Unfinished };

    /// <summary>
    /// Describes the session as one whose current conversation is that of a segment. On another provider the model is still to be chosen.
    /// </summary>
    /// <param name="engine">The tool of the segment.</param>
    /// <param name="segment">The segment.</param>
    /// <returns>The record.</returns>
    public PromptSessionRecord On(IPromptEngine engine, PromptSegment segment)
    {
        PromptSessionRecord on = this with { Engine = engine, Setup = segment.Setup, FromEnvironment = segment.FromEnvironment, AiSessionId = segment.AiSessionId, ForkedFrom = segment.ForkedFrom, ForkedAt = segment.ForkedAt, Handover = segment.Handover, Since = segment.Since, Received = segment.Received };
        return engine.Provider == Engine.Provider ? on : on with { Model = null, ModelSettings = new Dictionary<string, string>(), ModelChoice = null, ModelVersion = null, EffortLevel = null, RanModel = null, RanVersion = null, NativeSearch = false };
    }

    /// <summary>
    /// Describes the session as it is after a move to another provider or account: back in a conversation it had there, or in a new one.
    /// </summary>
    /// <param name="route">What the session runs on then.</param>
    /// <returns>The record.</returns>
    public PromptSessionRecord MovedTo(PromptHelperRoute route)
    {
        IPromptEngine next = route.Service.Engine;
        List<PromptSegment> segments = [.. ToLink().Segments];

        // A conversation the tool never made holds nothing.
        if (segments[^1].Conversation is null)
        {
            segments.RemoveAt(segments.Count - 1);
        }

        int known = segments.FindLastIndex(segment => segment.Provider == next.Provider && segment.Setup.HasAccountOf(route.Setup) && segment.Received && segment.Conversation is not null);
        PromptSegment entered;

        if (known >= 0 && known == segments.Count - 1)
        {
            entered = segments[known] with { Setup = route.Setup, FromEnvironment = route.FromEnvironment };
            segments.RemoveAt(known);
        }
        else
        {
            PromptSegment? resumed = known >= 0 ? segments[known] : null;
            string? id = segments.Count == 0 ? null : Guid.NewGuid().ToString("N")[..12];
            entered = new() { Provider = next.Provider, Setup = route.Setup, FromEnvironment = route.FromEnvironment, AiSessionId = resumed?.AiSessionId, ForkedFrom = resumed?.ForkedFrom, ForkedAt = resumed?.ForkedAt, Handover = id, Since = known + 1, Received = id is null };
        }

        return On(next, entered) with { Earlier = segments, IsMoved = true };
    }

    /// <inheritdoc />
    public bool Equals(PromptSessionRecord? other)
        => other is not null && Id == other.Id && ReferenceEquals(Engine, other.Engine) && SameProcess(other) && SameModel(other) && SameStored(other) && ForkedFrom == other.ForkedFrom && ForkedAt == other.ForkedAt && WorkingFolder == other.WorkingFolder && WorkspacePath == other.WorkspacePath && IsSystemAccessAllowed == other.IsSystemAccessAllowed && AiSessionId == other.AiSessionId;

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(Id, Engine, Model?.Id, AiSessionId);
}
