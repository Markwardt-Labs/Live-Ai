namespace Markwardt.LiveAi;

/// <summary>
/// Turns a stored link into a running <see cref="IPromptSession" />.
/// </summary>
internal interface IPromptSessionOpener
{
    /// <summary>
    /// Opens a session.
    /// </summary>
    /// <param name="link">What is stored about the session.</param>
    /// <param name="service">The tool service that opens the session.</param>
    /// <param name="engine">The command line tool the session runs on.</param>
    /// <param name="apiKey">The API key to run with, or <see langword="null" /> to use the configured subscription.</param>
    /// <param name="hold">The lock of the session, which the session lets go when it is closed, or <see langword="null" /> for none. When the session cannot be opened, the caller still holds it.</param>
    /// <param name="environment">The environment the session runs in until it is closed, or <see langword="null" /> for an empty one.</param>
    /// <param name="folders">The folders the application chose for it, which have been checked, or <see langword="null" /> for none.</param>
    /// <returns>The session.</returns>
    IPromptSession Open(PromptSessionLink link, IPromptToolService service, IPromptEngine engine, string? apiKey, IPromptSessionLock? hold = null, PromptEnvironment? environment = null, PromptSessionFolders? folders = null);

    /// <summary>
    /// Refuses options that cannot be given to a session.
    /// </summary>
    /// <param name="options">The options, or <see langword="null" /> for none.</param>
    /// <param name="link">What is stored about the session, or <see langword="null" /> for a new one.</param>
    /// <exception cref="ArgumentException">Something in them is not allowed.</exception>
    /// <exception cref="PromptException">They allow a shell where the workspace is not to be changed.</exception>
    void Check(PromptSessionOptions? options, PromptSessionLink? link);
}

/// <inheritdoc />
/// <param name="store">Keeps the links.</param>
/// <param name="runner">Runs the engine's process.</param>
/// <param name="toolHost">Starts the servers that offer the caller's tools.</param>
/// <param name="libraryTools">Builds the library's file tools.</param>
/// <param name="logger">The caller's logger, or <see langword="null" /> for none.</param>
/// <param name="time">The clock the sessions run on, or <see langword="null" /> for the system's.</param>
internal sealed class PromptSessionOpener(IPromptSessionStore store, ITurnRunner runner, IPromptToolHost toolHost, IPromptLibraryTools libraryTools, ILogger? logger = null, TimeProvider? time = null) : IPromptSessionOpener
{
    /// <inheritdoc />
    public IPromptSession Open(PromptSessionLink link, IPromptToolService service, IPromptEngine engine, string? apiKey, IPromptSessionLock? hold = null, PromptEnvironment? environment = null, PromptSessionFolders? folders = null)
    {
        if (link.WorkspacePath is not null && !Directory.Exists(link.WorkspacePath))
        {
            throw PromptException.NoWorkspace(link.WorkspacePath);
        }

        PromptSessionRecord record = link.ToRecord(engine);
        PromptSession session = new(record, apiKey, store, service, engine, runner, toolHost, libraryTools, this, logger, time, null, environment, hold, folders);

        if (hold is not null)
        {
            hold.Session = session;
        }

        return session;
    }

    /// <inheritdoc />
    public void Check(PromptSessionOptions? options, PromptSessionLink? link)
    {
        if (options is null)
        {
            return;
        }

        PromptSessionRules rules = new([.. libraryTools.GetReservedNames(), LibraryToolNames.Respond]);
        rules.Check(options);
        rules.CheckAccess(options.IsShellAllowed ?? link?.IsShellAllowed ?? false, options.IsWorkspaceWriteAllowed ?? link?.IsWorkspaceWriteAllowed ?? true);
    }
}
