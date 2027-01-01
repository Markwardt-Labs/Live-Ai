namespace Markwardt.LiveAi;

/// <summary>
/// Builds the tools that let the AI work on an <see cref="IStore" />.
/// </summary>
internal interface IPromptLibraryTools
{
    /// <summary>
    /// Gets the names of the file tools, which a caller's own tools cannot use.
    /// </summary>
    IReadOnlyList<string> Names { get; }

    /// <summary>
    /// Gets the name of the shell tool, which a caller's own tools cannot use either.
    /// </summary>
    string ShellName { get; }

    /// <summary>
    /// Gets the name of the tool that asks the user a question, which a caller's own tools cannot use either.
    /// </summary>
    string AskName { get; }

    /// <summary>
    /// Gets the name of the tool that shows the AI an image, which a caller's own tools cannot use either.
    /// </summary>
    string ImageName { get; }

    /// <summary>
    /// Gets the name of the tool that fetches a web page, which a caller's own tools cannot use either.
    /// </summary>
    string FetchName { get; }

    /// <summary>
    /// Gets the name of the tool that downloads a file into a store, which a caller's own tools cannot use either.
    /// </summary>
    string DownloadName { get; }

    /// <summary>
    /// Gets the name of the tool that searches the web, which a caller's own tools cannot use either.
    /// </summary>
    string SearchName { get; }

    /// <summary>
    /// Gets the name of the tool that makes images, which a caller's own tools cannot use either.
    /// </summary>
    string GenerateImageName { get; }

    /// <summary>
    /// Gets the first part of a path that is in the session storage (the <c>.liveai-session</c> of <c>.liveai-session/notes.txt</c>), which the file tools and the descriptions of the tools use.
    /// </summary>
    string SessionName { get; }

    /// <summary>
    /// Gets the first part of a path that is in the temporary folder of the session (the <c>.liveai-temp</c> of <c>.liveai-temp/page.html</c>), which the file tools and the descriptions of the tools use.
    /// </summary>
    string TempName { get; }

    /// <summary>
    /// Gets the name of the tool that tells the time, which a caller's own tools cannot use either.
    /// </summary>
    string TimeName { get; }

    /// <summary>
    /// Gets the name of the tool that finds tools, which a caller's own tools cannot use either.
    /// </summary>
    string ToolSearchName { get; }

    /// <summary>
    /// Gets the name of the tool that hands a task to a helper, which a caller's own tools cannot use either.
    /// </summary>
    string DelegateName { get; }

    /// <summary>
    /// Gets the names of the tools that follow background tasks, which a caller's own tools cannot use either.
    /// </summary>
    IReadOnlyList<string> TaskNames { get; }

    /// <summary>
    /// Builds the tools for a store.
    /// </summary>
    /// <param name="store">The files the tools work on, with the session storage at <see cref="SessionName" /> and the temporary folder at <see cref="TempName" /> in its top level.</param>
    /// <returns>The tools.</returns>
    IReadOnlyList<PromptTool> Create(IStore store);

    /// <summary>
    /// Builds the tool that puts a question to the user.
    /// </summary>
    /// <param name="ask">Gets the user's reply to a question.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateAsk(PromptAsker ask);

    /// <summary>
    /// Builds the tool that runs shell commands on this machine.
    /// </summary>
    /// <param name="workingFolder">The folder commands start in unless the AI names another.</param>
    /// <param name="tasks">The background tasks of the session, which a command started in the background becomes one of.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateShell(string workingFolder, IPromptTasks tasks);

    /// <summary>
    /// Builds the tool that shows the AI an image of a store.
    /// </summary>
    /// <param name="store">The files the image is read from, with the session storage and the temporary folder at their names in its top level.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateImage(IStore store);

    /// <summary>
    /// Builds the tool that fetches a web page.
    /// </summary>
    /// <returns>The tool.</returns>
    PromptTool CreateFetch();

    /// <summary>
    /// Builds the tool that downloads a file from the web into a store without it passing through the conversation.
    /// </summary>
    /// <param name="store">Where the file is saved, with the temporary folder at <see cref="TempName" /> in its top level, which is where a file goes when the AI gives no path.</param>
    /// <param name="limit">Gives the most bytes a download may have, at the moment of the download.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateDownload(IStore store, Func<long> limit);

    /// <summary>
    /// Builds the tool of <see cref="CreateFetch" /> for an AI kept to its workspace, which reaches the public internet only.
    /// </summary>
    /// <returns>The tool.</returns>
    PromptTool CreatePublicFetch();

    /// <summary>
    /// Builds the tool of <see cref="CreateDownload" /> for an AI kept to its workspace, which reaches the public internet only.
    /// </summary>
    /// <param name="store">As for <see cref="CreateDownload" />.</param>
    /// <param name="limit">As for <see cref="CreateDownload" />.</param>
    /// <returns>The tool.</returns>
    PromptTool CreatePublicDownload(IStore store, Func<long> limit);

    /// <summary>
    /// Builds the tool that searches the web: through a service of the application's, or without one by reading the HTML page of DuckDuckGo, for an engine that has no web search of its own. The latter spaces its requests and stops for a while when it is turned away.
    /// </summary>
    /// <param name="service">The application's search, or <see langword="null" /> for DuckDuckGo.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateSearch(IPromptSearch? service = null);

    /// <summary>
    /// Builds the tool that tells the current date and time.
    /// </summary>
    /// <returns>The tool.</returns>
    PromptTool CreateTime();

    /// <summary>
    /// Builds the tool that makes an image with a generator and saves it in a store.
    /// </summary>
    /// <param name="store">Where the images are saved, with the session storage and the temporary folder at their names in its top level.</param>
    /// <param name="generator">Makes the images, and decides what the tool offers.</param>
    /// <param name="isEditing">Whether the session allows images to be edited, which the generator has to be able to do as well.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateGenerateImage(IStore store, IPromptImageGenerator generator, bool isEditing = false);

    /// <summary>
    /// Builds the tool that finds out which tools the AI has.
    /// </summary>
    /// <param name="tools">Gives the tools the AI is offered at the moment the tool is called.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateToolSearch(Func<IReadOnlyList<PromptTool>> tools);

    /// <summary>
    /// Builds the tool that hands a task to a helper AI.
    /// </summary>
    /// <param name="run">Runs a task in a helper and returns what it answered, from the task, whether the helper is given the conversation so far, and the name of the chosen helper or <see langword="null" />.</param>
    /// <param name="tasks">The background tasks of the session, which a task handed over in the background becomes one of.</param>
    /// <param name="helpers">The helpers the AI can choose by name, of which it is shown the names and descriptions.</param>
    /// <param name="isChoiceRequired">Whether the AI has to name one.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateDelegate(Func<string, bool, string?, CancellationToken, Task<string>> run, IPromptTasks tasks, IReadOnlyList<PromptHelper> helpers, bool isChoiceRequired);

    /// <summary>
    /// Creates the tools with which the AI waits for, reads and stops its background tasks.
    /// </summary>
    /// <param name="tasks">The background tasks of the session.</param>
    /// <returns>The tools.</returns>
    PromptTool[] CreateTasks(IPromptTasks tasks);
}

/// <inheritdoc />
/// <param name="files">Builds the file tools.</param>
/// <param name="web">Builds the tools that reach the web.</param>
/// <param name="images">Builds the tools for images.</param>
/// <param name="shell">Builds the shell tool.</param>
/// <param name="following">Builds the tools for helpers and background tasks.</param>
/// <param name="everyday">Builds the rest.</param>
internal sealed class PromptLibraryTools(IFileTools files, IWebTools web, IImageTools images, IShellTools shell, ITaskTools following, IEverydayTools everyday) : IPromptLibraryTools
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptLibraryTools" /> class with the library's own parts.
    /// </summary>
    /// <param name="handler">Sends the web requests of the tools, or <see langword="null" /> for a handler of its own.</param>
    /// <param name="time">The clock the tools run on, or <see langword="null" /> for the system's.</param>
    public PromptLibraryTools(HttpMessageHandler? handler = null, TimeProvider? time = null)
        : this(new FileTools(), new WebTools(handler, time), new ImageTools(), new ShellTools(), new TaskTools(), new EverydayTools(time))
    {
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Names => files.Names;

    /// <inheritdoc />
    public string ShellName => LibraryToolNames.Shell;

    /// <inheritdoc />
    public string AskName => LibraryToolNames.Ask;

    /// <inheritdoc />
    public string ImageName => LibraryToolNames.Image;

    /// <inheritdoc />
    public string FetchName => LibraryToolNames.Fetch;

    /// <inheritdoc />
    public string DownloadName => LibraryToolNames.Download;

    /// <inheritdoc />
    public string SearchName => LibraryToolNames.Search;

    /// <inheritdoc />
    public string GenerateImageName => LibraryToolNames.GenerateImage;

    /// <inheritdoc />
    public string SessionName => PromptStorageNames.Session;

    /// <inheritdoc />
    public string TempName => PromptStorageNames.Temp;

    /// <inheritdoc />
    public string TimeName => LibraryToolNames.Time;

    /// <inheritdoc />
    public string ToolSearchName => LibraryToolNames.ToolSearch;

    /// <inheritdoc />
    public string DelegateName => LibraryToolNames.Delegate;

    /// <inheritdoc />
    public IReadOnlyList<string> TaskNames { get; } = [LibraryToolNames.TaskWait, LibraryToolNames.TaskOutput, LibraryToolNames.TaskStop];

    /// <inheritdoc />
    public IReadOnlyList<PromptTool> Create(IStore store)
        => files.Create(store);

    /// <inheritdoc />
    public PromptTool CreateAsk(PromptAsker ask)
        => everyday.CreateAsk(ask);

    /// <inheritdoc />
    public PromptTool CreateShell(string workingFolder, IPromptTasks tasks)
        => shell.Create(workingFolder, tasks);

    /// <inheritdoc />
    public PromptTool CreateImage(IStore store)
        => images.CreateView(store);

    /// <inheritdoc />
    public PromptTool CreateFetch()
        => web.CreateFetch();

    /// <inheritdoc />
    public PromptTool CreateDownload(IStore store, Func<long> limit)
        => web.CreateDownload(store, limit);

    /// <inheritdoc />
    public PromptTool CreatePublicFetch()
        => web.CreatePublicFetch();

    /// <inheritdoc />
    public PromptTool CreatePublicDownload(IStore store, Func<long> limit)
        => web.CreatePublicDownload(store, limit);

    /// <inheritdoc />
    public PromptTool CreateSearch(IPromptSearch? service = null)
        => web.CreateSearch(service);

    /// <inheritdoc />
    public PromptTool CreateTime()
        => everyday.CreateTime();

    /// <inheritdoc />
    public PromptTool CreateGenerateImage(IStore store, IPromptImageGenerator generator, bool isEditing = false)
        => images.CreateGenerate(store, generator, isEditing);

    /// <inheritdoc />
    public PromptTool CreateToolSearch(Func<IReadOnlyList<PromptTool>> tools)
        => everyday.CreateToolSearch(tools);

    /// <inheritdoc />
    public PromptTool CreateDelegate(Func<string, bool, string?, CancellationToken, Task<string>> run, IPromptTasks tasks, IReadOnlyList<PromptHelper> helpers, bool isChoiceRequired)
        => following.CreateDelegate(run, tasks, helpers, isChoiceRequired);

    /// <inheritdoc />
    public PromptTool[] CreateTasks(IPromptTasks tasks)
        => following.CreateFollowing(tasks);
}

/// <summary>
/// Extends <see cref="IPromptLibraryTools" /> with what is derived from its names.
/// </summary>
internal static class PromptLibraryToolsExtensions
{
    extension(IPromptLibraryTools tools)
    {
        /// <summary>
        /// Lists every name the library's own tools take, which a caller's tool cannot use. Respond, which the session offers itself, is not among them.
        /// </summary>
        /// <returns>The names.</returns>
        public IReadOnlyList<string> GetReservedNames()
            => [.. tools.Names, tools.ShellName, tools.AskName, tools.ImageName, tools.FetchName, tools.DownloadName, tools.SearchName, tools.GenerateImageName, tools.TimeName, tools.ToolSearchName, tools.DelegateName, .. tools.TaskNames];
    }
}
