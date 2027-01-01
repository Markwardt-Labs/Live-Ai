namespace Markwardt.LiveAi;

/// <summary>
/// The settings of an <see cref="IPromptSession" />, which are read here and changed one at a time by assigning to them, at any time; <see cref="IPromptSession.Apply" /> changes several together. Nothing is applied at once: the session takes all the settings together when the next prompt starts, so changing several costs at most one restart of the AI's process, and a prompt that is running keeps what it started with. All of it is stored with the session, so a session that is loaded starts with it, and a change is written to the session's file at once in the background without waiting for a prompt or for the session to close; the tools, MCP servers and asker are in <see cref="IPromptSessionTransientConfiguration" />. A value that is not allowed throws at the moment it is set and changes nothing, and once the session is disposed every change fails as <see cref="PromptFailureKind.Disposed" />.
/// </summary>
public interface IPromptSessionConfiguration
{
    /// <summary>
    /// Gets or sets which model runs: a general <see cref="PromptCapability" /> (<see cref="PromptCapability.Balanced" /> by default), from which the library picks the model of the tool that fits, or a model named with <see cref="PromptModelTarget.Named" />. It takes effect when the next prompt starts, and the conversation goes on. A named model or version the tool no longer offers is replaced, and a <see cref="PromptNoticeEvent" /> says so. It is stored with the session.
    /// </summary>
    /// <exception cref="ArgumentNullException">Assigning <see langword="null" />.</exception>
    PromptModelTarget Model { get; set; }

    /// <summary>
    /// Gets or sets how much effort the model puts into each prompt: a general <see cref="PromptEffort" /> (<see cref="PromptEffort.High" /> by default), which the library maps to the nearest level the chosen model offers, or a level named with <see cref="PromptEffortTarget.Named" />. A model with no such setting ignores it. It is stored with the session.
    /// </summary>
    /// <exception cref="ArgumentNullException">Assigning <see langword="null" />.</exception>
    PromptEffortTarget Effort { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the AI gets a shell tool (<c>shell</c>) with which it can run any command on this machine, as the user the host process runs as, with that user's full rights. It is <see langword="false" /> by default. This is outside everything else the library limits: the confinement of the file tools (<see cref="IsSystemAccessAllowed" />) does not apply to what a command can reach, so turn it on only for an AI and a task that deserve that trust. The tool starts commands in the workspace folder unless the AI gives a working directory.
    /// </summary>
    /// <exception cref="PromptException">Assigning <see langword="true" /> while <see cref="IsWorkspaceWriteAllowed" /> is off (<see cref="PromptFailureKind.Configuration" />, <c>shell_writes</c>).</exception>
    bool IsShellAllowed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the AI's file tools can use any path on this machine and not only the ones inside the workspace, <see langword="false" /> by default. While it is <see langword="false" /> a path that leads outside, absolute or relative and also through a link, is refused; when it is <see langword="true" /> the workspace is only where relative paths start. The workspace is <see cref="IPromptSession.WorkspacePath" />, and the session storage and temporary folder refuse paths that leave them either way. It applies to every tool that reads or writes files, <c>view_image</c> included, and not to the shell, which is not confined by anything. It is stored with the session.
    /// </summary>
    bool IsSystemAccessAllowed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the tools can change the workspace, <see langword="true" /> by default. While it is <see langword="false" />, everything the AI writes, downloads and generates goes to the session storage and the temporary folder and nowhere else on this machine, whatever <see cref="IsSystemAccessAllowed" /> says, and its helpers and the branches of the session have the same. <see cref="IPromptSession.Workspace" /> keeps to it too. A shell could change anything, so the two are never allowed together. Background tasks that began while the workspace could be changed are stopped when the first prompt starts that cannot. The application's own tools and the external MCP servers do what they do. It is stored with the session.
    /// </summary>
    /// <exception cref="PromptException">Assigning <see langword="false" /> while <see cref="IsShellAllowed" /> is on (<see cref="PromptFailureKind.Configuration" />, <c>shell_writes</c>).</exception>
    bool IsWorkspaceWriteAllowed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the AI can use the web: read a web page or other text from an http or https address (<c>fetch_url</c>), save a file from one (<c>download_url</c>), and search the web. With <see cref="IPromptSessionTransientConfiguration.Search" /> set, the AI searches through that. Otherwise, when the AI's tool has a web search of its own (Claude Code and Codex do) the AI is allowed to use it, and the library does not filter what it searches or reads there; and when it has none the AI is given a tool, <c>search_web</c>, that asks DuckDuckGo's plain HTML page, which needs no key and no other software but is best effort: the page is read, not an API, so it can change or turn the library away, and the library spaces its requests at least two seconds apart and stops for a minute when it is turned away. The two tools work as this machine, with its network access (addresses on the local network and on this machine included), but for an AI that is kept to its workspace, with neither the shell nor system access or by <see cref="IToolProcessStarter.Confines" />, they reach public addresses only. It is <see langword="false" /> by default and stored with the session, and changing it ends a kept process of a tool that takes its web search when it starts.
    /// </summary>
    bool IsWebAllowed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the AI can make images, with the service the environment names (<see cref="PromptEnvironment.ImageGeneration" />, an <see cref="OpenAiImageSetup" /> or a <see cref="LocalImageSetup" />). It is <see langword="false" /> by default. While it is <see langword="true" /> and the environment has an image generation setup, the AI is offered <c>generate_image</c>, which saves each image as a file where the AI says and never replaces a file, and only what the service supports; without a setup in the environment the AI has no such tool. The model is the library's choice. Images can cost money or take a graphics card for minutes, so the AI is told to ask for only what it needs. The setup is that of the environment the session was created or loaded in, so the key and the service are never stored with the session, only this switch is, and the name <c>generate_image</c> is taken.
    /// </summary>
    bool IsImageGenerationAllowed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the AI can edit images, which sends files to the image service. It is <see langword="false" /> by default. It does nothing without <see cref="IsImageGenerationAllowed" />, an image generation setup and a generator that can edit (<see cref="PromptImageFeatures.Editing" />). While it does, <c>generate_image</c> takes existing images to edit, each edit saved as a new file, and an image attached to a prompt or sent into running work is also saved in the session storage, under <c>.liveai-session/attachments/</c>, so that the AI can edit it. Only this switch is stored. A change applies from the next prompt, and holds for helpers and branches too.
    /// </summary>
    bool IsImageEditingAllowed { get; set; }

    /// <summary>
    /// Gets or sets custom instructions for the AI, added to the library's own guidance for every prompt of the session, or <see langword="null" /> for none; blank instructions mean none. They can be changed at any time and the next prompt follows the current ones: Claude Code renders its system prompt again when it resumes, and for Codex, which keeps the instructions a conversation started with, the library adds the new ones to the conversation as a developer message with the next prompt.
    /// </summary>
    string? Instructions { get; set; }

    /// <summary>
    /// Gets or sets how the session storage and the temporary folder behave: how much the session storage holds in memory before using files, its largest single file, and how long unused temporary files are kept (see <see cref="PromptStorageSettings" />). It is stored with the session, and is read when a prompt starts.
    /// </summary>
    /// <exception cref="ArgumentException">Assigning a value: a limit is not allowed.</exception>
    PromptStorageSettings Storage { get; set; }

    /// <summary>
    /// Gets or sets what the AI may hand to helpers with its <c>delegate</c> tool, <see cref="PromptDelegation.Open" /> by default. It is stored with the session and taken when the next prompt starts.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Assigning a value that is not defined.</exception>
    PromptDelegation Delegation { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a background task that ends without the AI hearing of it, while the session is waiting or during work whose reply did not take it up, starts a new turn with its result, which uses tokens without a prompt. It is <see langword="false" /> by default and stored with the session. A task that the AI or an interrupt stopped never starts one, and neither does one that had ended when an interrupt came. The turn is reported like any other work.
    /// </summary>
    bool IsTaskFollowUpAllowed { get; set; }

    /// <summary>
    /// Gets or sets about how often the AI reports what it has done and what comes next while it works, or <see langword="null" />, the default, for no such reports. This is best effort: the AI is asked for them, and when the interval passes during a prompt without a message from it, a note is sent into the running work, which the tool takes only between its steps. The reports are ordinary messages. Helpers and one-off requests in a fork make none. It is stored with the session and applies from the next prompt.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Assigning a time that is not positive, or longer than 49 days.</exception>
    TimeSpan? StatusInterval { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the AI is asked to say in a sentence or two what it understood before it starts on a request. It is <see langword="false" /> by default. This is best effort, and a model that thinks before it writes thinks before it confirms. The confirmation is an ordinary message. Helpers and one-off requests in a fork give none. It is stored with the session and applies from the next prompt.
    /// </summary>
    bool IsReceiptConfirmed { get; set; }

    /// <summary>
    /// Gets or sets the helpers the AI can choose by name, none by default. Assign the whole list; show the user what is in it and leave out what is switched off, since the list is the only limit. It is stored with the session, with the API keys in its setups in plain text like the session's own, and branches keep it. A change applies from the next prompt, ending a kept process if needed.
    /// </summary>
    /// <exception cref="ArgumentNullException">Assigning <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">A helper is <see langword="null" />, has a name that is not allowed or is used twice, a blank description, or no setup, model or effort.</exception>
    IReadOnlyList<PromptHelper> Helpers { get; set; }

    /// <summary>
    /// Gets or sets the application's own labels for the session, each a name and a value, none by default. The library only keeps them: <see cref="IPrompter.List" /> gives them with each session, so that an application can find the ones of a project or a user, and the AI is not told of them. Assign the whole set. Names are told apart by their case. They are stored with the session in plain text, and branches start with them.
    /// </summary>
    /// <exception cref="ArgumentNullException">Assigning <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">A name is blank, or a value is <see langword="null" />.</exception>
    IReadOnlyDictionary<string, string> Labels { get; set; }

    /// <summary>
    /// Gets or sets how long the session is without work and background tasks before the process of its tool is ended, which frees its memory, or <see langword="null" />, the default, to keep the process until the session is closed. Nothing else changes: the session stays open and keeps its conversation, tools, watchers and grants, and whatever needs the process next (a prompt, <see cref="IPromptSession.GetContext" />, <see cref="IPromptSession.Compact" />) starts it again, which takes the tool a moment. External MCP servers that the tool started end and start with it. It is stored with the session.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Assigning a time that is not positive, or longer than 49 days.</exception>
    TimeSpan? IdleRelease { get; set; }
}
