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

    /// <summary>
    /// Makes disposing leave what is in the folders the application chose, for a session that could not be opened.
    /// </summary>
    void Abandon();

    /// <summary>
    /// Gets a value indicating whether the places are those of another session.
    /// </summary>
    bool IsBorrowed { get; }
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
    /// <param name="reach">Gives the program that works on the files where the commands run, for a workspace and for what gives the temporary folder it is to be given, or <see langword="null" /> when all work is done here.</param>
    /// <param name="chosenTemp">The folder the application chose as the temporary folder, or <see langword="null" /> for the library's own.</param>
    public PromptSessionFiles(string folder, IStoragePool pool, string sessionName, string tempName, Func<DiskStore, Func<string?>, IFileProgram?>? reach = null, string? chosenTemp = null)
    {
        this.pool = pool;
        this.sessionName = sessionName;
        this.tempName = tempName;
        this.reach = reach;
        workspace = new DiskStore(Path.GetFullPath(folder), true);
        places = new PromptSharedFiles(pool.Create("session"), new SessionTemp(pool, () => Folder, chosen: chosenTemp, program: () => reach?.Invoke(Workspace, () => chosenTemp)), new ReadGrants());
        places.Temp.Claim();
    }

    private readonly object gate = new();

    private readonly IStoragePool pool;

    private readonly string sessionName;

    private readonly string tempName;

    private readonly Func<DiskStore, Func<string?>, IFileProgram?>? reach;

    private DiskStore workspace;

    private PromptSharedFiles places;

    private PromptFileView? view;

    private bool isBorrowed;

    /// <inheritdoc />
    public IStore Session => Share().Session;

    /// <inheritdoc />
    public bool IsBorrowed
    {
        get
        {
            lock (gate)
            {
                return isBorrowed;
            }
        }
    }

    private DiskStore Workspace
    {
        get
        {
            lock (gate)
            {
                return workspace;
            }
        }
    }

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
                DiskStore here = workspace;
                ISessionTemp temp = places.Temp;
                Func<IFileProgram?> program = () => reach?.Invoke(here, () => temp.IsChosen ? temp.Existing : null);
                GrantedStore readable = new(new ElsewhereStore(here, program), new DiskStore(workspace.Folder, false), places.Grants);
                // Above everything that could change the workspace, a copy made where the commands run among it.
                view = new PromptFileView(workspace.Folder, new MountedStore(isReadOnly ? new ReadOnlyStore(readable) : readable, new Dictionary<string, IStore> { [sessionName] = places.Session, [tempName] = new SessionTempStore(temp, tempName, program) }));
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
    public void Abandon()
    {
        lock (gate)
        {
            if (!isBorrowed)
            {
                places.Temp.Abandon();
            }
        }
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

        await temp.DisposeAsync();
        await pool.DisposeAsync();
    }
}
