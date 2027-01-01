namespace Markwardt.LiveAi;

/// <summary>
/// The places the AI of a session works on: the workspace, the session storage, the temporary folder and the folders it was granted to read.
/// </summary>
internal interface IPromptSessionFiles : IAsyncDisposable
{
    /// <summary>
    /// Gets the session storage.
    /// </summary>
    IStore Session { get; }

    /// <summary>
    /// Gets everything together as the file tools see it.
    /// </summary>
    /// <param name="isSandboxed">Whether paths outside the workspace are refused.</param>
    /// <param name="isReadOnly">Whether nothing but the session storage and the temporary folder can be changed.</param>
    /// <returns>The view.</returns>
    PromptFileView View(bool isSandboxed, bool isReadOnly = false);

    /// <summary>
    /// Makes another folder the workspace.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    void Enter(string folder);

    /// <summary>
    /// Sets how the session storage and the temporary folder behave, which a session that borrowed them leaves to their owner.
    /// </summary>
    /// <param name="settings">The settings.</param>
    void Configure(PromptStorageSettings settings);

    /// <summary>
    /// Lets the AI read a folder outside the workspace.
    /// </summary>
    /// <param name="folder">The full path of the folder, with links resolved.</param>
    /// <returns>Ends the grant when disposed.</returns>
    IDisposable Grant(string folder);

    /// <summary>
    /// Holds the temporary folder for a command that runs.
    /// </summary>
    /// <returns>The hold, which is disposed when the command ends.</returns>
    ICommandHold BeginCommand();

    /// <summary>
    /// Gets what a helper of the session uses with it.
    /// </summary>
    /// <returns>The shared places.</returns>
    PromptSharedFiles Share();

    /// <summary>
    /// Uses the places of another session in place of its own, which are given up. The other session clears them.
    /// </summary>
    /// <param name="shared">The places of the other session.</param>
    /// <returns>A task that completes when the own places are gone.</returns>
    Task Borrow(PromptSharedFiles shared);
}

/// <inheritdoc />
internal sealed class PromptSessionFiles : IPromptSessionFiles
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptSessionFiles" /> class.
    /// </summary>
    /// <param name="folder">The full path of the workspace.</param>
    /// <param name="pool">The storage of the session, which is disposed with this object.</param>
    /// <param name="sessionName">The first part of a path in the session storage.</param>
    /// <param name="tempName">The first part of a path in the temporary folder.</param>
    /// <param name="reach">Gives the store the AI works on the workspace through, or <see langword="null" /> to work on it directly.</param>
    public PromptSessionFiles(string folder, IStoragePool pool, string sessionName, string tempName, Func<DiskStore, IStore>? reach = null)
    {
        this.pool = pool;
        this.sessionName = sessionName;
        this.tempName = tempName;
        this.reach = reach ?? (store => store);
        workspace = new DiskStore(Path.GetFullPath(folder), true);
        places = new PromptSharedFiles(pool.Create("session"), new SessionTemp(pool, () => Folder), new ReadGrants());
    }

    private readonly object gate = new();

    private readonly IStoragePool pool;

    private readonly string sessionName;

    private readonly string tempName;

    private readonly Func<DiskStore, IStore> reach;

    private DiskStore workspace;

    private PromptSharedFiles places;

    private PromptFileView? view;

    private bool isBorrowed;

    /// <inheritdoc />
    public IStore Session => Share().Session;

    private string Folder
    {
        get
        {
            lock (gate)
            {
                return workspace.Folder;
            }
        }
    }

    /// <inheritdoc />
    public PromptFileView View(bool isSandboxed, bool isReadOnly = false)
    {
        lock (gate)
        {
            if (view is null || workspace.IsSandboxed != isSandboxed || view.Files.IsReadOnly != isReadOnly)
            {
                workspace = new DiskStore(workspace.Folder, isSandboxed);
                GrantedStore readable = new(reach(workspace), new DiskStore(workspace.Folder, false), places.Grants);
                // Above everything that could change the workspace, a copy made where the commands run among it.
                view = new PromptFileView(workspace.Folder, new MountedStore(isReadOnly ? new ReadOnlyStore(readable) : readable, new Dictionary<string, IStore> { [sessionName] = places.Session, [tempName] = new SessionTempStore(places.Temp) }));
            }

            return view;
        }
    }

    /// <inheritdoc />
    public void Enter(string folder)
    {
        lock (gate)
        {
            workspace = new DiskStore(folder, workspace.IsSandboxed);
            view = null;
        }
    }

    /// <inheritdoc />
    public void Configure(PromptStorageSettings settings)
    {
        lock (gate)
        {
            if (!isBorrowed && pool.Settings != settings)
            {
                pool.Settings = settings;
            }
        }
    }

    /// <inheritdoc />
    public IDisposable Grant(string folder)
        => Share().Grants.Add(folder);

    /// <inheritdoc />
    public ICommandHold BeginCommand()
        => Share().Temp.Command();

    /// <inheritdoc />
    public PromptSharedFiles Share()
    {
        lock (gate)
        {
            return places;
        }
    }

    /// <inheritdoc />
    public async Task Borrow(PromptSharedFiles shared)
    {
        lock (gate)
        {
            places = shared;
            view = null;
            isBorrowed = true;
        }

        await pool.DisposeAsync();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        ISessionTemp temp;

        lock (gate)
        {
            if (isBorrowed)
            {
                return;
            }

            temp = places.Temp;
        }

        temp.Dispose();
        await pool.DisposeAsync();
    }
}
