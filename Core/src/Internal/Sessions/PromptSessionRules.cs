namespace Markwardt.LiveAi;

/// <summary>
/// Says which settings a session can have.
/// </summary>
internal interface IPromptSessionRules
{
    /// <summary>
    /// Refuses options of which something is not allowed by itself.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentException">Something is not.</exception>
    void Check(PromptSessionOptions options);

    /// <summary>
    /// Refuses a shell in a session whose workspace is not to be changed, which the shell could do.
    /// </summary>
    /// <param name="isShellAllowed">Whether the shell is allowed.</param>
    /// <param name="isWorkspaceWriteAllowed">Whether the workspace can be changed.</param>
    /// <exception cref="PromptException">The one is and the other cannot.</exception>
    void CheckAccess(bool isShellAllowed, bool isWorkspaceWriteAllowed);

    /// <summary>
    /// Refuses a delegation that is not defined.
    /// </summary>
    /// <param name="delegation">The delegation.</param>
    /// <exception cref="ArgumentOutOfRangeException">It is not.</exception>
    void CheckDelegation(PromptDelegation delegation);

    /// <summary>
    /// Refuses a tool that cannot be offered.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="others">The other tools of the session.</param>
    /// <exception cref="ArgumentException">Its name is not allowed or taken, or its schema cannot be checked.</exception>
    void CheckTool(PromptTool tool, IReadOnlyList<PromptTool> others);

    /// <summary>
    /// Refuses helpers the AI could not choose among.
    /// </summary>
    /// <param name="given">The helpers.</param>
    /// <exception cref="ArgumentException">One lacks something, or its name is not allowed or used twice.</exception>
    void CheckHelpers(IReadOnlyList<PromptHelper> given);

    /// <summary>
    /// Refuses labels without a name or value.
    /// </summary>
    /// <param name="labels">The labels.</param>
    /// <exception cref="ArgumentException">One lacks something.</exception>
    void CheckLabels(IReadOnlyDictionary<string, string> labels);

    /// <summary>
    /// Refuses a time no timer can wait for.
    /// </summary>
    /// <param name="idle">The time, <see cref="Timeout.InfiniteTimeSpan" /> or <see langword="null" />.</param>
    /// <exception cref="ArgumentOutOfRangeException">It is not positive, or longer than a timer takes.</exception>
    void CheckIdleRelease(TimeSpan? idle);

    /// <summary>
    /// Refuses a time between status updates that cannot be kept.
    /// </summary>
    /// <param name="interval">The time, or <see langword="null" />.</param>
    /// <exception cref="ArgumentOutOfRangeException">It is not positive, or longer than a timer takes.</exception>
    void CheckStatusInterval(TimeSpan? interval);

    /// <summary>
    /// Refuses an MCP server that cannot be used.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="server">The server.</param>
    /// <exception cref="ArgumentException">Its name is not allowed, it is neither a command nor an address, or its headers cannot be sent.</exception>
    void CheckServer(string name, PromptMcpServer server);
}

/// <inheritdoc />
/// <param name="reservedToolNames">The names a caller's tool cannot use.</param>
internal sealed class PromptSessionRules(IReadOnlyList<string> reservedToolNames) : IPromptSessionRules
{
    private readonly Regex toolName = new("^[A-Za-z0-9_-]{1,64}$");

    private readonly IPromptSchema schemas = new PromptSchema();

    private readonly Regex headerName = new("^[A-Za-z0-9!#$%&'*+.^_`|~-]+$");

    private readonly Regex placeholder = new(@"\$[A-Za-z_{]|\{(env|file):");

    private readonly string reservedServerName = "liveai";

    private readonly TimeSpan longestTimer = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    /// <inheritdoc />
    public void Check(PromptSessionOptions options)
    {
        options.Storage?.Check();
        CheckDelegation(options.Delegation ?? PromptDelegation.Open);
        CheckHelpers(options.Helpers ?? []);
        CheckLabels(options.Labels ?? new Dictionary<string, string>());
        CheckIdleRelease(options.IdleRelease);
        CheckStatusInterval(options.StatusInterval);

        for (int index = 0; index < (options.Tools?.Count ?? 0); index++)
        {
            CheckTool(options.Tools![index], [.. options.Tools.Take(index)]);
        }

        foreach ((string name, PromptMcpServer server) in options.McpServers ?? new Dictionary<string, PromptMcpServer>())
        {
            CheckServer(name, server);
        }
    }

    /// <inheritdoc />
    public void CheckAccess(bool isShellAllowed, bool isWorkspaceWriteAllowed)
    {
        if (isShellAllowed && !isWorkspaceWriteAllowed)
        {
            throw new PromptException(PromptFailureKind.Configuration, "A session cannot have a shell while its workspace is not to be changed, since a command could change it.", "shell_writes");
        }
    }

    /// <inheritdoc />
    public void CheckDelegation(PromptDelegation delegation)
    {
        if (!Enum.IsDefined(delegation))
        {
            throw new ArgumentOutOfRangeException(nameof(delegation), delegation, "The delegation is not a defined value.");
        }
    }

    /// <inheritdoc />
    public void CheckTool(PromptTool tool, IReadOnlyList<PromptTool> others)
    {
        if (tool is null || !toolName.IsMatch(tool.Name) || reservedToolNames.Contains(tool.Name, StringComparer.OrdinalIgnoreCase) || others.Any(other => string.Equals(other.Name, tool.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Tool names must be 1 to 64 letters, digits, underscores and hyphens, unique, and not the name of a library tool.", nameof(tool));
        }

        if (tool.InputSchema.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"The input schema of the tool '{tool.Name}' has to be a JSON object.", nameof(tool));
        }

        try
        {
            schemas.Check(tool.InputSchema);
        }
        catch (ArgumentException exception)
        {
            throw new ArgumentException($"The arguments of the tool '{tool.Name}' could not be checked: {exception.Message}", nameof(tool), exception);
        }
    }

    /// <inheritdoc />
    public void CheckHelpers(IReadOnlyList<PromptHelper> given)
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

    /// <inheritdoc />
    public void CheckLabels(IReadOnlyDictionary<string, string> labels)
    {
        if (labels.Any(label => string.IsNullOrWhiteSpace(label.Key) || label.Value is null))
        {
            throw new ArgumentException("A label needs a name that is not blank and a value.", nameof(labels));
        }
    }

    /// <inheritdoc />
    public void CheckIdleRelease(TimeSpan? idle)
    {
        if (idle?.Limit is { } limit && (limit <= TimeSpan.Zero || limit > longestTimer))
        {
            throw new ArgumentOutOfRangeException(nameof(idle), limit, $"The time a session is idle before its process is ended has to be positive and at most {longestTimer.Days} days.");
        }
    }

    /// <inheritdoc />
    public void CheckStatusInterval(TimeSpan? interval)
    {
        if (interval?.Limit is { } limit && (limit <= TimeSpan.Zero || limit > longestTimer))
        {
            throw new ArgumentOutOfRangeException(nameof(interval), limit, $"The time between status updates has to be positive and at most {longestTimer.Days} days.");
        }
    }

    /// <inheritdoc />
    public void CheckServer(string name, PromptMcpServer server)
    {
        if (!toolName.IsMatch(name) || name == reservedServerName || server is null || (server.Command is null) == (server.Url is null) || (server.Command is null ? !(Uri.TryCreate(server.Url, UriKind.Absolute, out Uri? address) && address.Scheme is "http" or "https") : string.IsNullOrWhiteSpace(server.Command)))
        {
            throw new ArgumentException("An MCP server needs a name of 1 to 64 letters, digits, underscores and hyphens that is not liveai, and either a command or an http(s) address.", nameof(name));
        }

        if (server.Headers.Any(header => !headerName.IsMatch(header.Key) || header.Value is null || header.Value.Any(letter => letter is < ' ' or > '~')) || server.Headers.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() < server.Headers.Count)
        {
            throw new ArgumentException($"A header of the MCP server '{name}' has a name or a value that HTTP does not allow, or is given twice.", nameof(server));
        }

        // Claude Code, Copilot and OpenCode put variables and files in these places, and there is no way to write them that all leave alone.
        if (server.Headers.Values.Any(placeholder.IsMatch))
        {
            throw new ArgumentException($"A header of the MCP server '{name}' has the name of a variable or a file to fill in in its value, as '$NAME', '${{NAME}}', '{{env:NAME}}' or '{{file:path}}', which the tools would do.", nameof(server));
        }

        if (server.Headers.Count > 0 && (server.Url is null || server.BearerTokenVariable is not null && server.Headers.Keys.Contains("Authorization", StringComparer.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"The MCP server '{name}' can have headers only with an address, and the Authorization header only without a bearer token.", nameof(server));
        }
    }
}
