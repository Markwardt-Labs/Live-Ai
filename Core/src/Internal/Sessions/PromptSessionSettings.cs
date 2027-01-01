namespace Markwardt.LiveAi;

/// <summary>
/// The settings of a session: values that the caller sets whenever it likes and that the session takes, all at once, when the next prompt starts. Every setter and every change of a collection checks its value at once, and tells the session through <see cref="Changed" /> so that it can end a process that is no longer wanted.
/// </summary>
internal sealed class PromptSessionSettings : IPromptSessionConfiguration, IPromptSessionTransientConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptSessionSettings" /> class with the settings a session starts with.
    /// </summary>
    /// <param name="record">The session as it is opened: its settings start from the values in it.</param>
    /// <param name="reservedToolNames">The names a caller's tool cannot use.</param>
    public PromptSessionSettings(PromptSessionRecord record, IReadOnlyList<string> reservedToolNames)
    {
        rules = new PromptSessionRules(reservedToolNames);
        model = string.IsNullOrWhiteSpace(record.ModelChoice) ? record.Capability : PromptModelTarget.Named(record.ModelChoice, record.ModelVersion, record.Capability);
        effort = string.IsNullOrWhiteSpace(record.EffortLevel) ? record.Effort : PromptEffortTarget.Named(record.EffortLevel);
        isShellAllowed = record.IsShellAllowed;
        isSystemAccessAllowed = record.IsSystemAccessAllowed;
        isWorkspaceWriteAllowed = record.IsWorkspaceWriteAllowed;
        isWebAllowed = record.IsWebAllowed;
        isImageGenerationAllowed = record.IsImageGenerationAllowed;
        isImageEditingAllowed = record.IsImageEditingAllowed;
        isTaskFollowUpAllowed = record.IsTaskFollowUpAllowed;
        statusInterval = record.StatusInterval;
        isReceiptConfirmed = record.IsReceiptConfirmed;
        instructions = record.Instructions;
        storage = record.Storage;
        delegation = record.Delegation;
        helpers = record.Helpers;
        labels = record.Labels;
        idleRelease = record.IdleRelease;
        Tools = new GuardedList<PromptTool>(gate, rules.CheckTool, Begin, Notify);
        McpServers = new GuardedDictionary<PromptMcpServer>(gate, rules.CheckServer, Begin, Notify, record.McpServers);
    }

    private readonly object gate = new();

    private readonly IPromptSessionRules rules;

    private PromptModelTarget model;

    private PromptEffortTarget effort;

    private bool isShellAllowed;

    private bool isSystemAccessAllowed;

    private bool isWorkspaceWriteAllowed;

    private bool isWebAllowed;

    private bool isImageGenerationAllowed;

    private bool isImageEditingAllowed;

    private bool isTaskFollowUpAllowed;

    private TimeSpan? statusInterval;

    private bool isReceiptConfirmed;

    private PromptStorageSettings storage;

    private PromptDelegation delegation;

    private IReadOnlyList<PromptHelper> helpers;

    private IReadOnlyDictionary<string, string> labels;

    private TimeSpan? idleRelease;

    private PromptAsker? asker;

    private IPromptSearch? search;

    private PromptImageSetup? imageGeneration;

    private string? instructions;

    private string? applicationInstructions;

    private bool isDetailReported = true;

    private PromptSessionFolders? folders;

    private bool closed;

    /// <summary>
    /// Occurs after a setting changed, on the thread that changed it and without a lock held.
    /// </summary>
    public event Action? Changed;

    /// <inheritdoc />
    public string? TempFolder
    {
        get
        {
            lock (gate)
            {
                return folders?.Temp;
            }
        }
    }

    /// <inheritdoc />
    public string? SessionStorageFolder
    {
        get
        {
            lock (gate)
            {
                return folders?.SessionStorage;
            }
        }
    }

    /// <inheritdoc />
    public PromptModelTarget Model
    {
        get
        {
            lock (gate)
            {
                return model;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Set(() => model = value);
        }
    }

    /// <inheritdoc />
    public PromptEffortTarget Effort
    {
        get
        {
            lock (gate)
            {
                return effort;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Set(() => effort = value);
        }
    }

    /// <inheritdoc />
    public bool IsShellAllowed
    {
        get
        {
            lock (gate)
            {
                return isShellAllowed;
            }
        }

        set => Set(() =>
        {
            rules.CheckAccess(value, isWorkspaceWriteAllowed);
            isShellAllowed = value;
        });
    }

    /// <inheritdoc />
    public bool IsSystemAccessAllowed
    {
        get
        {
            lock (gate)
            {
                return isSystemAccessAllowed;
            }
        }

        set => Set(() => isSystemAccessAllowed = value);
    }

    /// <inheritdoc />
    public bool IsWorkspaceWriteAllowed
    {
        get
        {
            lock (gate)
            {
                return isWorkspaceWriteAllowed;
            }
        }

        set => Set(() =>
        {
            rules.CheckAccess(isShellAllowed, value);
            isWorkspaceWriteAllowed = value;
        });
    }

    /// <inheritdoc />
    public bool IsWebAllowed
    {
        get
        {
            lock (gate)
            {
                return isWebAllowed;
            }
        }

        set => Set(() => isWebAllowed = value);
    }

    /// <inheritdoc />
    public bool IsImageGenerationAllowed
    {
        get
        {
            lock (gate)
            {
                return isImageGenerationAllowed;
            }
        }

        set => Set(() => isImageGenerationAllowed = value);
    }

    /// <inheritdoc />
    public bool IsImageEditingAllowed
    {
        get
        {
            lock (gate)
            {
                return isImageEditingAllowed;
            }
        }

        set => Set(() => isImageEditingAllowed = value);
    }

    /// <inheritdoc />
    public bool IsTaskFollowUpAllowed
    {
        get
        {
            lock (gate)
            {
                return isTaskFollowUpAllowed;
            }
        }

        set => Set(() => isTaskFollowUpAllowed = value);
    }

    /// <inheritdoc />
    public TimeSpan? StatusInterval
    {
        get
        {
            lock (gate)
            {
                return statusInterval;
            }
        }

        set
        {
            rules.CheckStatusInterval(value);
            Set(() => statusInterval = value?.Limit);
        }
    }

    /// <inheritdoc />
    public bool IsReceiptConfirmed
    {
        get
        {
            lock (gate)
            {
                return isReceiptConfirmed;
            }
        }

        set => Set(() => isReceiptConfirmed = value);
    }

    /// <inheritdoc />
    public PromptStorageSettings Storage
    {
        get
        {
            lock (gate)
            {
                return storage;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Check();
            Set(() => storage = value);
        }
    }

    /// <inheritdoc />
    public PromptAsker? Asker
    {
        get
        {
            lock (gate)
            {
                return asker;
            }
        }

        set => Set(() => asker = value);
    }

    /// <inheritdoc />
    public IPromptSearch? Search
    {
        get
        {
            lock (gate)
            {
                return search;
            }
        }

        set => Set(() => search = value);
    }

    /// <inheritdoc />
    public PromptImageSetup? ImageGeneration
    {
        get
        {
            lock (gate)
            {
                return imageGeneration;
            }
        }

        set => Set(() => imageGeneration = value);
    }

    /// <inheritdoc />
    public string? Instructions
    {
        get
        {
            lock (gate)
            {
                return instructions;
            }
        }

        set => Set(() => instructions = Given(value));
    }

    /// <inheritdoc />
    public string? ApplicationInstructions
    {
        get
        {
            lock (gate)
            {
                return applicationInstructions;
            }
        }

        set => Set(() => applicationInstructions = Given(value));
    }

    /// <inheritdoc />
    public bool IsDetailReported
    {
        get
        {
            lock (gate)
            {
                return isDetailReported;
            }
        }

        set => Set(() => isDetailReported = value);
    }

    /// <inheritdoc />
    public PromptDelegation Delegation
    {
        get
        {
            lock (gate)
            {
                return delegation;
            }
        }

        set
        {
            rules.CheckDelegation(value);
            Set(() => delegation = value);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<PromptHelper> Helpers
    {
        get
        {
            lock (gate)
            {
                return helpers;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            PromptHelper[] given = [.. value];
            rules.CheckHelpers(given);
            PromptHelperList copy = new(given);
            Set(() => helpers = copy);
        }
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Labels
    {
        get
        {
            lock (gate)
            {
                return labels;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            PromptLabels copy = new(value);
            rules.CheckLabels(copy);
            Set(() => labels = copy);
        }
    }

    /// <inheritdoc />
    public TimeSpan? IdleRelease
    {
        get
        {
            lock (gate)
            {
                return idleRelease;
            }
        }

        set
        {
            rules.CheckIdleRelease(value);
            Set(() => idleRelease = value?.Limit);
        }
    }

    /// <summary>
    /// Gets the caller's tools, with the operations the session itself needs.
    /// </summary>
    public GuardedList<PromptTool> Tools { get; }

    /// <summary>
    /// Gets the external MCP servers by name.
    /// </summary>
    public GuardedDictionary<PromptMcpServer> McpServers { get; }

    IList<PromptTool> IPromptSessionTransientConfiguration.Tools => Tools;

    IDictionary<string, PromptMcpServer> IPromptSessionTransientConfiguration.McpServers => McpServers;

    /// <summary>
    /// Takes the settings as they are now.
    /// </summary>
    /// <returns>A copy that does not change afterwards.</returns>
    public PromptSessionSettingsSnapshot Snapshot()
    {
        lock (gate)
        {
            return new PromptSessionSettingsSnapshot
            {
                Model = model,
                Effort = effort,
                IsShellAllowed = isShellAllowed,
                IsSystemAccessAllowed = isSystemAccessAllowed,
                IsWorkspaceWriteAllowed = isWorkspaceWriteAllowed,
                IsWebAllowed = isWebAllowed,
                IsImageGenerationAllowed = isImageGenerationAllowed,
                IsImageEditingAllowed = isImageEditingAllowed,
                IsTaskFollowUpAllowed = isTaskFollowUpAllowed,
                StatusInterval = statusInterval,
                IsReceiptConfirmed = isReceiptConfirmed,
                Asker = asker,
                Search = search,
                ImageGeneration = imageGeneration,
                Instructions = instructions,
                ApplicationInstructions = applicationInstructions,
                IsDetailReported = isDetailReported,
                Storage = storage,
                Delegation = delegation,
                Helpers = helpers,
                Labels = labels,
                IdleRelease = idleRelease,
                McpServers = McpServers.Copy(),
                Tools = Tools.Copy()
            };
        }
    }

    /// <summary>
    /// Notes the folders the application chose when the session was opened, which is not a change of a setting.
    /// </summary>
    /// <param name="chosen">The folders, or <see langword="null" /> for none.</param>
    public void UseFolders(PromptSessionFolders? chosen)
    {
        lock (gate)
        {
            folders = chosen;
        }
    }

    /// <summary>
    /// Sets everything the options hold, and nothing when something in them is not allowed.
    /// </summary>
    /// <param name="options">The options, of which <see langword="null" /> leaves a setting as it is.</param>
    public void Apply(PromptSessionOptions options)
    {
        if (options.TempFolder is not null || options.SessionStorageFolder is not null)
        {
            throw new ArgumentException("The folders of a session are given when it is opened and cannot be changed while it is open.", nameof(options));
        }

        // Copied first, so that what is checked is what is set.
        options = options with { Helpers = options.Helpers?.ToArray(), Labels = options.Labels is null ? null : new PromptLabels(options.Labels), Tools = options.Tools?.ToArray(), McpServers = options.McpServers?.ToDictionary(StringComparer.Ordinal) };
        rules.Check(options);

        Set(() =>
        {
            rules.CheckAccess(options.IsShellAllowed ?? isShellAllowed, options.IsWorkspaceWriteAllowed ?? isWorkspaceWriteAllowed);
            model = options.Model ?? model;
            effort = options.Effort ?? effort;
            instructions = options.Instructions is null ? instructions : Given(options.Instructions);
            applicationInstructions = options.ApplicationInstructions is null ? applicationInstructions : Given(options.ApplicationInstructions);
            isDetailReported = options.IsDetailReported ?? isDetailReported;
            isShellAllowed = options.IsShellAllowed ?? isShellAllowed;
            isSystemAccessAllowed = options.IsSystemAccessAllowed ?? isSystemAccessAllowed;
            isWorkspaceWriteAllowed = options.IsWorkspaceWriteAllowed ?? isWorkspaceWriteAllowed;
            isWebAllowed = options.IsWebAllowed ?? isWebAllowed;
            isImageGenerationAllowed = options.IsImageGenerationAllowed ?? isImageGenerationAllowed;
            isImageEditingAllowed = options.IsImageEditingAllowed ?? isImageEditingAllowed;
            isTaskFollowUpAllowed = options.IsTaskFollowUpAllowed ?? isTaskFollowUpAllowed;
            statusInterval = options.StatusInterval is { } status ? status.Limit : statusInterval;
            isReceiptConfirmed = options.IsReceiptConfirmed ?? isReceiptConfirmed;
            storage = options.Storage ?? storage;
            delegation = options.Delegation ?? delegation;
            helpers = options.Helpers is null ? helpers : new PromptHelperList(options.Helpers);
            labels = options.Labels ?? labels;
            idleRelease = options.IdleRelease is { } idle ? idle.Limit : idleRelease;
            asker = options.Asker ?? asker;
            search = options.Search ?? search;
            imageGeneration = options.ImageGeneration ?? imageGeneration;

            if (options.Tools is not null)
            {
                Tools.Replace(options.Tools);
            }

            if (options.McpServers is not null)
            {
                McpServers.Replace(options.McpServers);
            }
        });
    }

    /// <summary>
    /// Puts the general choice in place of a model or effort level asked for by name, for a session that now runs on another provider. It is done after <see cref="Close" /> too and without raising <see cref="Changed" />, since the move is not a change of the caller's.
    /// </summary>
    public void Generalize()
    {
        lock (gate)
        {
            PromptSessionSettingsSnapshot general = Snapshot().Generalized();
            model = general.Model;
            effort = general.Effort;
        }
    }

    /// <summary>
    /// Stops accepting changes, which then throw a <see cref="PromptException" />.
    /// </summary>
    public void Close()
    {
        lock (gate)
        {
            closed = true;
        }
    }

    private string? Given(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text;

    private void Set(Action assign)
    {
        lock (gate)
        {
            Begin();
            assign();
        }

        Notify();
    }

    private void Begin()
    {
        PromptException.ThrowIfClosed(closed);
    }

    private void Notify()
        => Changed?.Invoke();
}
