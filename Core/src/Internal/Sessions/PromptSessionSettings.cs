namespace Markwardt.LiveAi;

/// <summary>
/// The settings of a session: values that the caller sets whenever it likes and that the session takes, all at once, when the next prompt starts. Every setter and every change of a collection checks its value at once, and tells the session through <see cref="Changed" /> so that it can end a process that is no longer wanted.
/// </summary>
internal sealed class PromptSessionSettings : IPromptSessionConfiguration, IPromptSessionTransientConfiguration
{
    private readonly object gate = new();

    private readonly Regex toolName = new("^[A-Za-z0-9_-]{1,64}$");

    private readonly IReadOnlyList<string> reservedToolNames;

    private readonly string reservedServerName = "liveai";

    private PromptModelTarget model;

    private PromptEffortTarget effort;

    private bool isShellAllowed;

    private bool isSystemAccessAllowed;

    private bool isWebAllowed;

    private bool isImageGenerationAllowed;

    private bool isTaskFollowUpAllowed;

    private PromptStorageSettings storage;

    private PromptDelegation delegation;

    private IReadOnlyList<PromptHelper> helpers;

    private PromptAsker? asker;

    private IPromptSearch? search;

    private string? instructions;

    private bool closed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptSessionSettings" /> class with the settings a session starts with.
    /// </summary>
    /// <param name="record">The session as it is opened: its settings start from the values in it.</param>
    /// <param name="reservedToolNames">The names a caller's tool cannot use.</param>
    public PromptSessionSettings(PromptSessionRecord record, IReadOnlyList<string> reservedToolNames)
    {
        this.reservedToolNames = reservedToolNames;
        model = string.IsNullOrWhiteSpace(record.ModelChoice) ? record.Capability : PromptModelTarget.Named(record.ModelChoice, record.ModelVersion, record.Capability);
        effort = string.IsNullOrWhiteSpace(record.EffortLevel) ? record.Effort : PromptEffortTarget.Named(record.EffortLevel);
        isShellAllowed = record.IsShellAllowed;
        isSystemAccessAllowed = record.IsSystemAccessAllowed;
        isWebAllowed = record.IsWebAllowed;
        isImageGenerationAllowed = record.IsImageGenerationAllowed;
        isTaskFollowUpAllowed = record.IsTaskFollowUpAllowed;
        instructions = record.Instructions;
        storage = record.Storage;
        delegation = record.Delegation;
        helpers = record.Helpers;
        Tools = new GuardedList<PromptTool>(gate, CheckTool, Begin, Notify);
        McpServers = new GuardedDictionary<PromptMcpServer>(gate, CheckServer, Begin, Notify, record.McpServers);
    }

    /// <summary>
    /// Occurs after a setting changed, on the thread that changed it and without a lock held.
    /// </summary>
    public event Action? Changed;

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

        set => Set(() => isShellAllowed = value);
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
    public string? Instructions
    {
        get
        {
            lock (gate)
            {
                return instructions;
            }
        }

        set => Set(() => instructions = string.IsNullOrWhiteSpace(value) ? null : value);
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
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The delegation is not a defined value.");
            }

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
            CheckHelpers(given);
            PromptHelperList copy = new(given);
            Set(() => helpers = copy);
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
                IsWebAllowed = isWebAllowed,
                IsImageGenerationAllowed = isImageGenerationAllowed,
                IsTaskFollowUpAllowed = isTaskFollowUpAllowed,
                Asker = asker,
                Search = search,
                Instructions = instructions,
                Storage = storage,
                Delegation = delegation,
                Helpers = helpers,
                McpServers = McpServers.Copy(),
                Tools = Tools.Copy()
            };
        }
    }

    /// <summary>
    /// Stops accepting changes, which then throw <see cref="ObjectDisposedException" />.
    /// </summary>
    public void Close()
    {
        lock (gate)
        {
            closed = true;
        }
    }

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
        if (closed)
        {
            throw new ObjectDisposedException("The session was disposed.");
        }
    }

    private void Notify()
        => Changed?.Invoke();

    private void CheckTool(PromptTool tool, IReadOnlyList<PromptTool> others)
    {
        if (!toolName.IsMatch(tool.Name) || reservedToolNames.Contains(tool.Name, StringComparer.OrdinalIgnoreCase) || others.Any(other => string.Equals(other.Name, tool.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Tool names must be 1 to 64 letters, digits, underscores and hyphens, unique, and not the name of a library tool.", nameof(tool));
        }
    }

    private void CheckHelpers(IReadOnlyList<PromptHelper> given)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);

        foreach (PromptHelper helper in given)
        {
            if (helper is null || helper.Name is null || !toolName.IsMatch(helper.Name) || !names.Add(helper.Name) || string.IsNullOrWhiteSpace(helper.Description) || helper.Setup is null || helper.Model is null || helper.Effort is null)
            {
                throw new ArgumentException("A helper needs a unique name of 1 to 64 letters, digits, underscores and hyphens, a description, a setup, a model and an effort.", nameof(given));
            }
        }
    }

    private void CheckServer(string name, PromptMcpServer server)
    {
        if (!toolName.IsMatch(name) || name == reservedServerName || server is null || (server.Command is null) == (server.Url is null) || (server.Command is null ? !(Uri.TryCreate(server.Url, UriKind.Absolute, out Uri? address) && address.Scheme is "http" or "https") : string.IsNullOrWhiteSpace(server.Command)))
        {
            throw new ArgumentException("An MCP server needs a name of 1 to 64 letters, digits, underscores and hyphens that is not liveai, and either a command or an http(s) address.", nameof(name));
        }
    }
}
