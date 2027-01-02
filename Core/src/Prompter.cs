namespace Markwardt.LiveAi;

/// <summary>
/// The entry point of the library: creates, loads, lists, deletes and tests the AI sessions of the tools it drives (Claude Code, Codex, GitHub Copilot, and OpenCode for models on this machine or the network). A session is stored in a folder, so it outlives the process that created it and can be loaded by another. Which tool a call is about, and the key it signs in with, is what the <see cref="PromptSetup" /> it is given says; where the tools are is the <see cref="IPrompter.Environment" />.
/// </summary>
/// <remarks>
/// <see cref="IAsyncDisposable.DisposeAsync" /> closes the sessions the prompter has open, as the <see cref="IAsyncDisposable.DisposeAsync" /> of each does, ends the model servers it started (<see cref="PromptEnvironment.LocalServerCommands" />), and completes when all are cleaned up. It creates and loads none afterwards, which fails as <see cref="PromptFailureKind.Disposed" />.
/// </remarks>
public interface IPrompter : IAsyncDisposable
{
    /// <summary>
    /// Gets how things run where the library is used: where each tool is and keeps its configuration, the default keys and addresses, the image generation service, and where commands run. Without another one each tool is found on the <c>PATH</c>. <see cref="Reconfigure" /> replaces it.
    /// </summary>
    PromptEnvironment Environment { get; }

    /// <summary>
    /// Gets the accounts of the tools: signing in and out, several side by side, and what is linked to them.
    /// </summary>
    IPromptAccounts Accounts { get; }

    /// <summary>
    /// Gets the tools as programs on this machine: finding and installing them.
    /// </summary>
    IPromptTools Tools { get; }

    /// <summary>
    /// Replaces the environment, for everything asked of the prompter from now on. A session that is open keeps the one it was created or loaded with until it is closed, as do its branches and helpers, except that the tool and key of a setup it is given later (<see cref="IPromptSession.Switch" />, a helper with a setup of its own) come from the environment there is then.
    /// </summary>
    /// <param name="environment">The new environment, such as <c>prompter.Environment with { ... }</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="environment" /> is <see langword="null" />.</exception>
    void Reconfigure(PromptEnvironment environment);

    /// <summary>
    /// Creates a session on the tool the setup is for and stores it under a new identifier. The tool's own session starts with the first prompt, and the model is chosen then.
    /// </summary>
    /// <param name="setup">The tool, its sign in, and the workspace: a <see cref="ClaudeSetup" />, <see cref="CodexSetup" />, <see cref="CopilotSetup" /> or <see cref="LocalSetup" />. A Claude Code, Codex or Copilot setup without an API key gets the one of the environment (<see cref="PromptEnvironment.ClaudeApiKey" />, <see cref="PromptEnvironment.CodexApiKey" />, <see cref="PromptEnvironment.CopilotApiKey" />), if it has one.</param>
    /// <param name="options">What the session starts with, or <see langword="null" /> for the defaults.</param>
    /// <param name="cancellation">Cancels the creation.</param>
    /// <returns>The new session, which the caller disposes.</returns>
    /// <exception cref="ArgumentException"><paramref name="setup" /> is <see langword="null" />, or something in <paramref name="options" /> is not allowed. No session was made.</exception>
    /// <exception cref="PromptException">The workspace folder does not exist (<see cref="PromptFailureKind.WorkspaceMissing" />), or something cannot be used (<see cref="PromptFailureKind.Configuration" />): the setup is of a kind the library does not know, local models have none named, a shell is allowed while the workspace is not to be changed, or images are allowed and the environment cannot make them, such as with an empty API key. The account the setup names has to have been signed in to, or it is <see cref="PromptFailureKind.Authentication" /> (<c>missing_account</c>).</exception>
    Task<IPromptSession> Create(PromptSetup setup, PromptSessionOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Asks a single question: a temporary session is made as <see cref="Create" /> makes one, given the prompt and deleted when the work has ended, however it ends, so that no list shows it and nothing of it stays, the conversation of the tool included. What the AI changes in the workspace of the setup stays; without one it works in a folder that is deleted with the session. The extension methods that read the answer into a type (<see cref="PrompterExtensions" />) are built on this.
    /// </summary>
    /// <param name="setup">The tool, its sign in, and the workspace, as for <see cref="Create" />.</param>
    /// <param name="prompt">The prompt.</param>
    /// <param name="options">What the session starts with and what goes along with the prompt, or <see langword="null" /> for the defaults.</param>
    /// <param name="cancellation">Ends the work in progress. The task ends when the session is deleted.</param>
    /// <returns>What came of it, as of <see cref="IPromptWork.Result" />: a failure of the work is told in it and not thrown, as is that the prompter was closed meanwhile (<see cref="PromptFailureKind.Disposed" />).</returns>
    /// <exception cref="ArgumentException">An argument is <see langword="null" />, or something in <paramref name="options" /> is not allowed, as for <see cref="Create" /> and <see cref="IPromptSession.Request" />.</exception>
    /// <exception cref="PromptException">No session can be made, for the reasons <see cref="Create" /> fails, or a file cannot be given to the provider (<see cref="PromptFailureKind.Unsupported" />).</exception>
    Task<PromptResult> Ask(PromptSetup setup, string prompt, PromptAskOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Loads a stored session, which continues the same conversation. The session records which tool runs it and the setup it was made with, so its identifier is all it takes; the tool is found as the current <see cref="Environment" /> says, and the key is the one of its setup or, when it was created with the one of the environment, the one the environment has now. Everything in its configuration comes back (the capability and effort, the switches, among them whether image generation is allowed, and the instructions), while the image generation service itself, with its key, is the one of the current environment. A session that is just being closed in this process is waited for. What the caller gave the session object itself (tools, external servers, the asker, the search) is given again in <paramref name="options" />.
    /// </summary>
    /// <param name="id">The identifier of the session (<see cref="IPromptSession.Id" />).</param>
    /// <param name="options">What is different from now on, and what is not stored, or <see langword="null" /> for nothing.</param>
    /// <param name="cancellation">Cancels the load.</param>
    /// <returns>The session, which the caller disposes.</returns>
    /// <exception cref="ArgumentException">Something in <paramref name="options" /> is not allowed. The stored session has not changed.</exception>
    /// <exception cref="PromptException">There is no such session, or the tool no longer has its conversation (<see cref="PromptFailureKind.NotFound" />); it is open, here or in another process (<see cref="PromptFailureKind.WrongState" />); its workspace folder is gone (<see cref="PromptFailureKind.WorkspaceMissing" />); it uses the API key or address of the environment, which has none now (<see cref="PromptFailureKind.Authentication" />); or it was stored without its setup or, for local models, without the model to run (<c>missing_setup</c>), the options allow a shell while the workspace is not to be changed, or the setup or the image generation of the environment cannot be used (<see cref="PromptFailureKind.Configuration" />). The codes that tell these apart are on <see cref="PromptException" />.</exception>
    Task<IPromptSession> Load(string id, PromptSessionOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Continues a stored session with the setup the application uses now, or creates one when there is none to continue, for an application that keeps the identifier and wants to go on whatever changed meanwhile. A stored session is moved when the setup names another workspace, as <see cref="Move" /> does, and when its setup is another than the one given (or takes another key or address of the environment than it did) it is switched, as <see cref="IPromptSession.Switch" /> does, so that afterwards it runs as a session created with the setup would. What it was stored with need not work any more: its key, its workspace folder or the model of a local session may be gone. Everything is checked before something is changed.
    /// </summary>
    /// <param name="id">The identifier of the session, or <see langword="null" /> when there is none yet. A new session is made when nothing is stored under it, or when the provider no longer has the conversation, in which case the stored session stays until it is deleted.</param>
    /// <param name="setup">The setup, as for <see cref="Create" />. Without a workspace a stored session stays where it is.</param>
    /// <param name="options">What a new session starts with, and what is different from now on for a stored one, as for <see cref="Load" />, or <see langword="null" /> for nothing. They hold for the provider of the setup, so a model can be named.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The session, and what was done to have it.</returns>
    /// <exception cref="ArgumentException"><paramref name="setup" /> is <see langword="null" />, or something in <paramref name="options" /> is not allowed.</exception>
    /// <exception cref="PromptException">The stored session is open (<see cref="PromptFailureKind.WrongState" />) or cannot be read, the workspace folder does not exist (<see cref="PromptFailureKind.WorkspaceMissing" />), or the setup cannot be used, for the reasons <see cref="Create" /> fails.</exception>
    Task<PromptOpened> LoadOrCreate(string? id, PromptSetup setup, PromptSessionOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Reads what is stored of a session: its setup, configuration and labels. Nothing is opened or changed, <see cref="PromptSessionInfo.LastLoaded" /> included, so it works for a session that is open, too, of which a change made just then may not be stored yet, and for one that could not be loaded.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>What is stored.</returns>
    /// <exception cref="PromptException">There is no such session (<see cref="PromptFailureKind.NotFound" />), or its file cannot be read.</exception>
    Task<PromptSessionDetails> Read(string id, CancellationToken cancellation = default);

    /// <summary>
    /// Deletes the stored sessions that were not used for a time, as <see cref="Delete" /> does, and never one that is open, here or in another process. One that cannot be deleted is logged and passed over.
    /// </summary>
    /// <param name="unused">How long a session was neither loaded nor given a prompt (<see cref="PromptSessionInfo.LastUsed" />).</param>
    /// <param name="filter">Says which of them are deleted, such as by their labels, or <see langword="null" /> for all.</param>
    /// <param name="cancellation">Cancels the work. What was deleted until then stays so.</param>
    /// <returns>The sessions that were deleted.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="unused" /> is negative.</exception>
    Task<IReadOnlyList<PromptSessionInfo>> Prune(TimeSpan unused, Func<PromptSessionInfo, bool>? filter = null, CancellationToken cancellation = default);

    /// <summary>
    /// Lists the stored sessions of every tool, the most recently loaded first (<see cref="PromptSessionInfo.LastLoaded" />).
    /// </summary>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>What is known about each session.</returns>
    Task<IReadOnlyList<PromptSessionInfo>> List(CancellationToken cancellation = default);

    /// <summary>
    /// Deletes a stored session for good: the link to the tool's conversation, the conversation itself, and the workspace folder the library made for it, with whatever the AI wrote there, so nothing is left to clean up; only where the tool is missing is a conversation it keeps left behind, which is logged. The tool it ran on is read from the session. A session this prompter has open is closed first, which cancels its prompt. A workspace folder the caller gave is not touched.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <param name="cancellation">Cancels the deletion.</param>
    /// <returns><see langword="true" /> when the session was there and is gone, <see langword="false" /> when there was no such session.</returns>
    /// <exception cref="PromptException">The session is open in another prompter or process (<see cref="PromptFailureKind.WrongState" />), or its conversation could not be removed. The session is still there.</exception>
    Task<bool> Delete(string id, CancellationToken cancellation = default);

    /// <summary>
    /// Moves a stored session to another workspace folder, which is what the library tracks as the place of a workspace, and keeps its conversation, without loading it: the folder it was in may be gone already, for instance because it was moved on disk, which is what loading a session cannot cope with. It does what <see cref="IPromptSession.Move" /> does for a session that is open: the tool's conversation is brought to the new folder where the tool keeps it by folder (Claude Code copies it and leaves the old copy), the folder the library made for a session that had none is removed, and the link is stored with the new folder. The system access switch and every other setting are kept. Nothing on disk is moved: the files of the workspace are the caller's.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <param name="workspacePath">The existing folder that is the session's workspace from now on, or <see langword="null" /> for the folder the library makes for the session in its data folder, which is made (empty) when it is not there.</param>
    /// <param name="cancellation">Cancels the move.</param>
    /// <returns>A task that completes once the session is moved.</returns>
    /// <exception cref="PromptException">There is no such session (<see cref="PromptFailureKind.NotFound" />), it is open (<see cref="PromptFailureKind.WrongState" />), the folder does not exist (<see cref="PromptFailureKind.WorkspaceMissing" />), it was stored without its setup (<see cref="PromptFailureKind.Configuration" />), or the tool's conversation could not be brought to the folder. Nothing has changed.</exception>
    Task Move(string id, string? workspacePath, CancellationToken cancellation = default);

    /// <summary>
    /// Lists the models a session of a tool can be told to run by name (<see cref="IPromptSessionConfiguration.Model" />), with their versions and effort levels, as the tool itself reports them for the account or key of the setup. The list is kept for a minute. When the tool cannot be asked, the models the library knows are listed, which <see cref="PromptModelList.IsFromTool" /> tells. For local models the setup needs only the server, which is asked itself each time: of Ollama the models that can call tools are listed, of any other server all of them, as it does not say which can.
    /// </summary>
    /// <param name="setup">The tool, and the key it signs in with (the one of the environment when the setup has none), or the server. The workspace is ignored.</param>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The models, and whether the tool listed them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="PromptException">The setup is of a kind the library does not know (<see cref="PromptFailureKind.Configuration" />), or a server of local models does not answer (<see cref="PromptFailureKind.Connection" />). The account the setup names has to have been signed in to, or it is <see cref="PromptFailureKind.Authentication" /> (<c>missing_account</c>).</exception>
    Task<PromptModelList> ListModels(PromptSetup setup, CancellationToken cancellation = default);

    /// <summary>
    /// Lists the models of an image service: the checkpoints of a Stable Diffusion server, for which the setup needs only the server and which <see cref="LocalImageSetup.Models" /> takes, or the image models an OpenAI key can use.
    /// </summary>
    /// <param name="setup">The service.</param>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The models, in the order of their names, with what each can do.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="PromptException">The service does not answer (<see cref="PromptFailureKind.Connection" />) or refused, for the reason the failure gives, the setup lacks what is needed to ask it (<see cref="PromptFailureKind.Configuration" />), or it is a generator of the application's own (<see cref="PromptFailureKind.Unsupported" />).</exception>
    Task<IReadOnlyList<PromptImageModel>> ListModels(PromptImageSetup setup, CancellationToken cancellation = default);

    /// <summary>
    /// Says what a choice of model and effort comes to on a tool right now, without creating a session or sending a prompt. A session makes the same choice when its prompt starts, from the models the tool lists then.
    /// </summary>
    /// <param name="setup">The tool, the key it signs in with (the one of the environment when the setup has none), and the models it sets for the capabilities. The workspace is ignored.</param>
    /// <param name="model">The model, general or named, or <see langword="null" /> for <see cref="PromptCapability.Balanced" />.</param>
    /// <param name="effort">The effort, general or named, or <see langword="null" /> for <see cref="PromptEffort.High" />.</param>
    /// <param name="cancellation">Cancels the choice.</param>
    /// <returns>The model and effort level that would run.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="PromptException">The setup cannot be used (<see cref="PromptFailureKind.Configuration" />), or the tool offers no usable model. The account the setup names has to have been signed in to, or it is <see cref="PromptFailureKind.Authentication" /> (<c>missing_account</c>).</exception>
    Task<PromptModelResolution> Resolve(PromptSetup setup, PromptModelTarget? model = null, PromptEffortTarget? effort = null, CancellationToken cancellation = default);

    /// <summary>
    /// Finds out whether a tool is usable, with the cheapest model it has and the smallest prompt that will do. A missing command, a missing sign in, a wrong key and a setup that cannot be run (local models that nothing names, say) all show up as the reason, and not as a failure in the middle of real work. Where the tool says how much of the subscription is used, the result carries that too.
    /// </summary>
    /// <param name="setup">The tool, and the key it signs in with (the one of the environment when the setup has none). The workspace is ignored.</param>
    /// <param name="cancellation">Cancels the test.</param>
    /// <returns>The result, which says why when the tool is not usable.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    Task<PromptTestResult> Test(PromptSetup setup, CancellationToken cancellation = default);

    /// <summary>
    /// Finds out without a prompt whether a tool is installed, which version it is and whether it is signed in. Only <see cref="Test" /> tells whether the sign-in or key works.
    /// </summary>
    /// <param name="setup">The tool, and the account or key it signs in with (the key of the environment when the setup has neither). The workspace is ignored.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The status, which holds what is wrong as well. It is about the program that sessions run, the command of the environment (<see cref="PromptEnvironment.ClaudeCommand" /> and so on), also when <see cref="IPromptTools.Find" /> finds the tool elsewhere. A setup for local models need not name a model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="PromptException">The setup cannot be run (<see cref="PromptFailureKind.Configuration" />).</exception>
    Task<PromptToolStatus> GetStatus(PromptSetup setup, CancellationToken cancellation = default);

    /// <summary>
    /// Reads how much of each limit of a subscription is used, without sending a prompt.
    /// </summary>
    /// <param name="setup">The tool and its account. The workspace is ignored.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The limits, or none for local models and for a setup that runs on an API key, of which the tools report none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="PromptException">The setup cannot be run (<see cref="PromptFailureKind.Configuration" />), or the tool is missing or reported no limits, as when it is not signed in.</exception>
    Task<IReadOnlyList<PromptWindow>> GetWindows(PromptSetup setup, CancellationToken cancellation = default);
}

/// <summary>
/// Conveniences for <see cref="IPrompter" />: an answer read into a type, and a token without options. Those that take a <see cref="JsonTypeInfo{T}" /> work in a trimmed application and with native AOT.
/// </summary>
public static class PrompterExtensions
{
    extension(IPrompter prompter)
    {
        /// <summary>
        /// Asks a single question, like <see cref="IPrompter.Ask" /> with the defaults.
        /// </summary>
        /// <param name="setup">The tool, its sign in, and the workspace.</param>
        /// <param name="prompt">The prompt.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>What came of it.</returns>
        /// <exception cref="ArgumentException">As for <see cref="IPrompter.Ask" />.</exception>
        /// <exception cref="PromptException">As for <see cref="IPrompter.Ask" />.</exception>
        public Task<PromptResult> Ask(PromptSetup setup, string prompt, CancellationToken cancellation)
            => prompter.Ask(setup, prompt, null, cancellation);

        /// <summary>
        /// Asks a single question whose answer is a <typeparamref name="T" />, which the AI is made to write as JSON.
        /// </summary>
        /// <typeparam name="T">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="setup">The tool, its sign in, and the workspace.</param>
        /// <param name="prompt">The prompt.</param>
        /// <param name="options">How to ask it, or <see langword="null" /> for the defaults. The schema of its request is replaced by the one of the type.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The result with the answer. One that does not follow the schema after two corrections, or is not a <typeparamref name="T" />, is a failure of the kind <see cref="PromptFailureKind.InvalidOutput" />.</returns>
        /// <exception cref="ArgumentException">As for <see cref="IPrompter.Ask" />.</exception>
        /// <exception cref="PromptException">As for <see cref="IPrompter.Ask" />.</exception>
        [RequiresUnreferencedCode("The type is read by reflection, which trimming can remove members of. Give its JsonTypeInfo instead.")]
        [RequiresDynamicCode("The type is read by code made at run time, which native AOT does not support. Give its JsonTypeInfo instead.")]
        [OverloadResolutionPriority(1)]
        public Task<PromptResult<T>> Ask<T>(PromptSetup setup, string prompt, PromptAskOptions? options = null, CancellationToken cancellation = default)
            => prompter.Answer(setup, prompt, PromptJson.Reflected<T>(), options, cancellation);

        /// <summary>
        /// Asks a single question whose answer is a <typeparamref name="T" />, which the AI is made to write as JSON.
        /// </summary>
        /// <typeparam name="T">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="setup">The tool, its sign in, and the workspace.</param>
        /// <param name="prompt">The prompt.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The result with the answer. One that does not follow the schema after two corrections, or is not a <typeparamref name="T" />, is a failure of the kind <see cref="PromptFailureKind.InvalidOutput" />.</returns>
        /// <exception cref="ArgumentException">As for <see cref="IPrompter.Ask" />.</exception>
        /// <exception cref="PromptException">As for <see cref="IPrompter.Ask" />.</exception>
        [RequiresUnreferencedCode("The type is read by reflection, which trimming can remove members of. Give its JsonTypeInfo instead.")]
        [RequiresDynamicCode("The type is read by code made at run time, which native AOT does not support. Give its JsonTypeInfo instead.")]
        public Task<PromptResult<T>> Ask<T>(PromptSetup setup, string prompt, CancellationToken cancellation)
            => prompter.Ask<T>(setup, prompt, null, cancellation);

        /// <summary>
        /// Asks a single question whose answer is a <typeparamref name="T" />, which the AI is made to write as JSON, read by generated code.
        /// </summary>
        /// <typeparam name="T">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="setup">The tool, its sign in, and the workspace.</param>
        /// <param name="prompt">The prompt.</param>
        /// <param name="type">How the answer is read. Of the generated code only the members of the type are used, not the options it was generated with, so the schema is the same as by reflection.</param>
        /// <param name="options">How to ask it, or <see langword="null" /> for the defaults. The schema of its request is replaced by the one of the type.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The result with the answer. One that does not follow the schema after two corrections, or is not a <typeparamref name="T" />, is a failure of the kind <see cref="PromptFailureKind.InvalidOutput" />.</returns>
        /// <exception cref="ArgumentException">As for <see cref="IPrompter.Ask" />.</exception>
        /// <exception cref="PromptException">As for <see cref="IPrompter.Ask" />.</exception>
        public Task<PromptResult<T>> Ask<T>(PromptSetup setup, string prompt, JsonTypeInfo<T> type, PromptAskOptions? options = null, CancellationToken cancellation = default)
            => prompter.Answer(setup, prompt, PromptJson.Unified(type), options, cancellation);

        /// <summary>
        /// Asks a single question whose answer is a <typeparamref name="T" />, which the AI is made to write as JSON, read by generated code.
        /// </summary>
        /// <typeparam name="T">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="setup">The tool, its sign in, and the workspace.</param>
        /// <param name="prompt">The prompt.</param>
        /// <param name="type">How the answer is read. Of the generated code only the members of the type are used, not the options it was generated with, so the schema is the same as by reflection.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The result with the answer. One that does not follow the schema after two corrections, or is not a <typeparamref name="T" />, is a failure of the kind <see cref="PromptFailureKind.InvalidOutput" />.</returns>
        /// <exception cref="ArgumentException">As for <see cref="IPrompter.Ask" />.</exception>
        /// <exception cref="PromptException">As for <see cref="IPrompter.Ask" />.</exception>
        public Task<PromptResult<T>> Ask<T>(PromptSetup setup, string prompt, JsonTypeInfo<T> type, CancellationToken cancellation)
            => prompter.Ask(setup, prompt, type, null, cancellation);

        private async Task<PromptResult<T>> Answer<T>(PromptSetup setup, string prompt, JsonTypeInfo<T> type, PromptAskOptions? options, CancellationToken cancellation)
        {
            (JsonElement schema, bool wrapped) = PromptJson.Output(type);
            PromptRequestOptions request = options?.Request ?? new();
            PromptResult result = await prompter.Ask(setup, prompt, (options ?? new()) with { Request = request with { Schema = schema, AllowedValues = PromptJson.Placed(request.AllowedValues, wrapped) } }, cancellation);
            return result.Read(type, wrapped);
        }
    }
}

/// <inheritdoc />
public sealed class Prompter : IPrompter
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Prompter" /> class.
    /// </summary>
    /// <param name="dataFolder">The folder that holds the stored sessions, or <see langword="null" /> for <c>Markwardt.LiveAi</c> in the local application data folder. A session can only be loaded by a prompter that uses the same folder as the one that created it.</param>
    /// <param name="logger">Where the library reports what its sessions do (state changes, processes and tool servers started, input given to running work and failures, at debug level for the routine and at warning level for failures), or <see langword="null" /> to report nothing. Prompts, answers and files are never logged.</param>
    /// <param name="time">The clock the sessions run on (the pauses of the web search, the times of prompts), or <see langword="null" /> for the system's. Give a <see cref="TimeProvider" /> that you control to test code that waits.</param>
    /// <param name="environment">Where the tools are and what sessions use of this machine, or <see langword="null" /> for a default one (see <see cref="Environment" />).</param>
    public Prompter(string? dataFolder = null, ILogger? logger = null, TimeProvider? time = null, PromptEnvironment? environment = null)
        : this(new PromptSessionStore(dataFolder, logger), new TurnRunner(), logger, time ?? TimeProvider.System, environment)
    {
    }

    private Prompter(IPromptSessionStore store, ITurnRunner runner, ILogger? logger, TimeProvider time, PromptEnvironment? environment)
        : this(store, new PromptSessionOpener(store, runner, new PromptToolHost(), new PromptLibraryTools(null, time), logger, time), runner, time, null, environment, logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Prompter" /> class from the parts it works with.
    /// </summary>
    /// <param name="store">Keeps the stored sessions.</param>
    /// <param name="opener">Makes the session objects.</param>
    /// <param name="runner">Runs the engines' processes.</param>
    /// <param name="time">The clock that dates the sessions.</param>
    /// <param name="engines">Makes the engine that drives the tool of some setup, or <see langword="null" /> for the real one.</param>
    /// <param name="environment">The environment, or <see langword="null" /> for a default one.</param>
    /// <param name="logger">Where the library reports, or <see langword="null" /> to report nothing.</param>
    internal Prompter(IPromptSessionStore store, IPromptSessionOpener opener, ITurnRunner runner, TimeProvider time, Func<PromptSetup, IPromptEngine>? engines, PromptEnvironment? environment = null, ILogger? logger = null)
    {
        this.logger = logger;
        log = new PromptLog(logger);
        current = environment ?? new();
        this.store = store;
        this.opener = opener;
        this.runner = runner;
        this.time = time;
        this.engines = engines;
        servers = new LocalServerHost(runner);
        definitions = new IProviderDefinition.Factory(servers);
        Accounts = new PromptAccounts(() => Environment, time);
        Tools = new PromptTools(() => Environment, new ToolFinder(), new ToolInstaller());
    }

    private readonly IPromptSessionStore store;

    private readonly IPromptSessionOpener opener;

    private readonly ITurnRunner runner;

    private readonly TimeProvider time;

    private readonly Func<PromptSetup, IPromptEngine>? engines;

    private readonly Dictionary<string, PromptToolService> services = [];

    private readonly ConcurrentDictionary<string, IPromptPlaces> places = new();

    private readonly IProviderDefinition.IFactory definitions;

    private readonly ILocalServerHost servers;

    private readonly IToolProgram programs = new ToolProgram();

    private readonly object gate = new();

    private readonly IPending asks = new Pending();

    private volatile PromptEnvironment current;

    private readonly ILogger? logger;

    private readonly IPromptLog log;

    private Task? swept;

    private volatile bool isDisposed;

    /// <summary>
    /// Gets the removal of the temporary sessions that programs that ended left, which the first session starts.
    /// </summary>
    internal Task Swept
    {
        get
        {
            lock (gate)
            {
                return swept ?? Task.CompletedTask;
            }
        }
    }

    /// <inheritdoc />
    public PromptEnvironment Environment => current;

    /// <inheritdoc />
    public IPromptAccounts Accounts { get; }

    /// <inheritdoc />
    public IPromptTools Tools { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        isDisposed = true;
        await Task.WhenAll(store.Locks.List().Select(session => session.DisposeAsync().AsTask()));
        await asks.Ended();
        servers.Dispose();
    }

    /// <inheritdoc />
    public void Reconfigure(PromptEnvironment environment)
        => current = environment ?? throw new ArgumentNullException(nameof(environment));

    // A session that is opened while the prompter is closed is not among those it closes, so it is closed here.
    private async Task<IPromptSession> Opened(Task<IPromptSession> opening)
    {
        IPromptSession session = await opening;

        if (isDisposed)
        {
            (session as PromptSession)?.Abandon();
            await session.DisposeAsync();
            throw Closed();
        }

        return session;
    }

    private void CheckOpen()
    {
        if (isDisposed)
        {
            throw Closed();
        }
    }

    private PromptException Closed()
        => new(PromptFailureKind.Disposed, "The prompter was closed.");

    /// <inheritdoc />
    public Task<IPromptSession> Create(PromptSetup setup, PromptSessionOptions? options = null, CancellationToken cancellation = default)
        => Opened(Make(setup, options, false, cancellation)).Reported(default, cancellation);

    /// <inheritdoc />
    public Task<PromptResult> Ask(PromptSetup setup, string prompt, PromptAskOptions? options = null, CancellationToken cancellation = default)
        => Answer(setup, prompt, options, cancellation).Reported(default, cancellation);

    private async Task<PromptResult> Answer(PromptSetup setup, string prompt, PromptAskOptions? options, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        using IDisposable pending = asks.Begin();
        PromptSession session = (PromptSession)await Make(setup, options?.Session, true, cancellation);

        try
        {
            CheckOpen();
            using IDisposable? watching = options?.Watcher is { } watcher ? session.Watch(watcher) : null;

            try
            {
                return await session.Ask(prompt, options?.Request, cancellation);
            }
            finally
            {
                await session.Delivered(cancellation);
            }
        }
        finally
        {
            await session.Discard();
        }
    }

    private async Task<IPromptSession> Make(PromptSetup setup, PromptSessionOptions? options, bool isTemporary, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        CheckOpen();
        PromptEnvironment environment = Environment;
        IProviderDefinition definition = definitions.Create(setup, environment);
        definition.Check();
        environment.CheckImages(options?.IsImageGenerationAllowed == true, options?.ImageGeneration);
        definition.CheckAccountFolder();
        SweepTemporary();
        PromptHelperRoute route = Route(definition, setup, definition.Taken, environment);
        return await route.Service.Create(new PromptToolServiceOptions { ApiKey = route.ApiKey, Setup = setup, FromEnvironment = route.FromEnvironment, Environment = environment, Given = options, WorkspacePath = setup.WorkspacePath, IsTemporary = isTemporary }, cancellation);
    }

    /// <inheritdoc />
    public Task<IPromptSession> Load(string id, PromptSessionOptions? options = null, CancellationToken cancellation = default)
        => Opened(Open(id, options, cancellation)).Reported(default, cancellation);

    private async Task<IPromptSession> Open(string id, PromptSessionOptions? options, CancellationToken cancellation = default)
    {
        CheckOpen();
        PromptSessionLink link = await Linked(id, cancellation);
        PromptSetup setup = link.Setup ?? throw Unreadable(id);

        if (setup is LocalSetup { Model: null, Models: null })
        {
            throw new PromptException(PromptFailureKind.Configuration, $"The session {id} was stored without the model it runs, which came from the environment of an earlier version, so it can only be loaded with a setup that names one (LoadOrCreate).", "missing_setup");
        }

        PromptEnvironment environment = Environment;
        IProviderDefinition definition = definitions.Create(setup, environment);
        definition.Check();
        environment.CheckImages(options?.IsImageGenerationAllowed ?? link.IsImageGenerationAllowed, options?.ImageGeneration);
        SweepTemporary();
        PromptHelperRoute route = Route(definition, setup, link.FromEnvironment, environment);
        return route.Problem is { } problem ? throw new PromptException(problem) : await route.Service.Load(id, new PromptToolServiceOptions { ApiKey = route.ApiKey, Environment = environment, Given = options }, cancellation);
    }

    /// <inheritdoc />
    public Task<PromptOpened> LoadOrCreate(string? id, PromptSetup setup, PromptSessionOptions? options = null, CancellationToken cancellation = default)
        => Continue(id, setup, options, cancellation).Reported(default, cancellation);

    private async Task<PromptOpened> Continue(string? id, PromptSetup setup, PromptSessionOptions? options, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        CheckOpen();

        if (Guid.TryParse(id, out Guid guid))
        {
            await store.Locks.Settle(guid, cancellation);

            if (await store.Find(guid, cancellation) is { } link)
            {
                try
                {
                    return await Continue(link, setup, options, cancellation);
                }
                catch (PromptException exception) when (exception.Failure is { Kind: PromptFailureKind.NotFound, Code: "session_missing" or "conversation_missing" })
                {
                    // It was deleted just now, or the provider lost what it would continue.
                }
            }
        }

        return new PromptOpened { Session = await Opened(Make(setup, options, false, cancellation)), IsNew = true };
    }

    private async Task<PromptOpened> Continue(PromptSessionLink link, PromptSetup setup, PromptSessionOptions? options, CancellationToken cancellation = default)
    {
        string id = link.Id.ToString("N");
        PromptSetup stored = link.Setup ?? throw Unreadable(id);
        PromptEnvironment environment = Environment;
        IProviderDefinition definition = definitions.Create(setup, environment);
        definition.Check();
        environment.CheckImages(options?.IsImageGenerationAllowed ?? link.IsImageGenerationAllowed, options?.ImageGeneration);
        definition.CheckAccountFolder();
        opener.Check(options, link);
        string? workspace = setup.WorkspaceOtherThan(link.WorkingFolder);
        bool isSwitched = !setup.IsStoredAs(stored) || link.FromEnvironment != definition.Taken;
        SweepTemporary();
        PromptHelperRoute route = Route(definition, setup, definition.Taken, environment);

        // What the stored setup lacks to run does not matter to one that is switched before its first prompt.
        PromptHelperRoute before = isSwitched ? Route(stored, link.FromEnvironment) : route;
        IPromptSession session = await Opened(before.Service.Load(id, new PromptToolServiceOptions { ApiKey = before.ApiKey, Environment = environment, Given = isSwitched ? new PromptSessionOptions { TempFolder = options?.TempFolder, SessionStorageFolder = options?.SessionStorageFolder } : options, WorkspacePath = workspace }, cancellation));

        if (isSwitched)
        {
            try
            {
                await ((PromptSession)session).Switch(route, cancellation);

                // After it, since a switch to another provider gives up a model that is named.
                session.Apply((options ?? new()) with { TempFolder = null, SessionStorageFolder = null });
            }
            catch
            {
                ((PromptSession)session).Abandon();
                await session.DisposeAsync();
                throw;
            }
        }

        return new PromptOpened { Session = session, IsMoved = workspace is not null, IsSwitched = isSwitched };
    }

    /// <inheritdoc />
    public async Task<PromptSessionDetails> Read(string id, CancellationToken cancellation = default)
        => (await Linked(id, cancellation).Reported(default, cancellation)).ToDetails();

    /// <inheritdoc />
    public Task<IReadOnlyList<PromptSessionInfo>> Prune(TimeSpan unused, Func<PromptSessionInfo, bool>? filter = null, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(unused, TimeSpan.Zero);
        return RemoveUnused(unused, filter ?? (_ => true), cancellation).Reported(default, cancellation);
    }

    private async Task<IReadOnlyList<PromptSessionInfo>> RemoveUnused(TimeSpan unused, Func<PromptSessionInfo, bool> filter, CancellationToken cancellation = default)
    {
        List<PromptSessionInfo> removed = [];

        foreach (PromptSessionLink link in (await store.List(cancellation)).Links.Where(link => !link.IsTemporary))
        {
            PromptSessionInfo info = link.ToInfo();

            // One that is open is not offered to the filter, which would take it for one that goes.
            if (time.GetUtcNow() - info.LastUsed < unused || store.Locks.Find(link.Id) is not null || !filter(info))
            {
                continue;
            }

            try
            {
                // It can have been opened and closed again since it was listed.
                if (await ServiceOf(link).DeleteIf(link.Id, found => found.ToInfo() == info, cancellation))
                {
                    removed.Add(info);
                }
            }
            catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.WrongState)
            {
                // It is open.
            }
            catch (Exception exception) when (exception is PromptException or IOException or UnauthorizedAccessException)
            {
                log.StorageProblem(info.Id, $"The unused session could not be deleted: {exception.Message}");
            }
        }

        return removed;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptSessionInfo>> List(CancellationToken cancellation = default)
        => [.. (await store.List(cancellation).Reported(default, cancellation)).Links.Where(link => !link.IsTemporary).Select(link => link.ToInfo())];

    /// <inheritdoc />
    public Task<bool> Delete(string id, CancellationToken cancellation = default)
        => Remove(id, cancellation).Reported(default, cancellation);

    private async Task<bool> Remove(string id, CancellationToken cancellation = default)
    {
        if (!Guid.TryParse(id, out Guid guid))
        {
            return false;
        }

        store.Locks.Find(guid)?.Dispose();
        await store.Locks.Settle(guid, cancellation);
        return await store.Find(guid, cancellation) is { } link && await ServiceOf(link).Delete(id, cancellation);
    }

    /// <inheritdoc />
    public async Task Move(string id, string? workspacePath, CancellationToken cancellation = default)
    {
        PromptSessionLink link = await Linked(id, cancellation).Reported(default, cancellation);
        await ServiceOf(link).Move(id, workspacePath, cancellation).Reported(default, cancellation);
    }

    /// <inheritdoc />
    public async Task<PromptModelList> ListModels(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        PromptEnvironment environment = Environment;
        IProviderDefinition definition = definitions.Create(setup, environment);

        if (setup is LocalSetup local)
        {
            definition.CheckAddress(local.Server);
            ILocalServer server = new LocalServer((local.Server ?? LocalSetup.DefaultServer).ToString(), null, new LocalDefinition(local, environment, servers).StartServer);
            return new PromptModelList { Models = (await server.List(cancellation).Reported(default, cancellation)).ToChoices(PromptProvider.Local), IsFromTool = true };
        }

        definition.CheckAccount();
        definition.CheckAccountFolder();
        PromptHelperRoute route = Route(definition, setup, definition.Taken, environment);
        return await route.Service.ListModels(route.ApiKey, cancellation).Reported(default, cancellation);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PromptImageModel>> ListModels(PromptImageSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return setup.ListModels(cancellation).Reported(default, cancellation);
    }

    /// <inheritdoc />
    public async Task<PromptModelResolution> Resolve(PromptSetup setup, PromptModelTarget? model = null, PromptEffortTarget? effort = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        PromptEnvironment environment = Environment;
        IProviderDefinition definition = definitions.Create(setup, environment);
        definition.Check();
        definition.CheckAccountFolder();
        PromptHelperRoute route = Route(definition, setup, definition.Taken, environment);
        PromptModelRequest request = new() { Model = model ?? PromptCapability.Balanced, Effort = effort ?? PromptEffort.High };
        PromptModelSelection selection = await route.Service.Select(request, route.ApiKey, cancellation).Reported(default, cancellation);

        return new PromptModelResolution
        {
            ModelId = selection.Model.Id,
            Name = string.IsNullOrWhiteSpace(selection.Model.Name) ? selection.Model.Id : selection.Model.Name,
            EffortLevel = selection.Model.EffortSetting() is { } setting ? selection.Settings.GetValueOrDefault(setting.Id) : null,
            Notes = selection.Notes
        };
    }

    /// <inheritdoc />
    public async Task<PromptTestResult> Test(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        PromptEnvironment environment = Environment;
        IProviderDefinition definition;

        try
        {
            definition = definitions.Create(setup, environment);
            definition.Check();
        }
        catch (PromptException exception)
        {
            return new PromptTestResult { Failure = exception.Failure };
        }

        if (definition.MissingAccount() is { } missing)
        {
            return new PromptTestResult { Failure = missing };
        }

        PromptHelperRoute route = Route(definition, setup, definition.Taken, environment);
        return await route.Service.Test(route.ApiKey, cancellation).Reported(default, cancellation);
    }

    /// <inheritdoc />
    public async Task<PromptToolStatus> GetStatus(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        PromptEnvironment environment = Environment;
        PromptSetup asked = AskingOnly(setup);
        IProviderDefinition definition = definitions.Create(asked, environment);
        definition.Check();
        PromptHelperRoute route = Route(definition, asked, definition.Taken, environment);
        IPromptEngine engine = route.Service.Engine;
        PromptToolStatus status = new() { IsInstalled = false, LowestVersion = engine.Support?.Lowest, TestedVersion = engine.Support?.Tested };

        if (programs.Locate(definition.Command) is not { } path)
        {
            return status with { Failure = new PromptFailure { Kind = PromptFailureKind.ToolMissing, Message = $"There is no program '{definition.Command}' for {engine.Identifier}.", IsRetryable = false } };
        }

        Version? version = await engine.ReadVersion(true, cancellation);
        PromptFailure? failure = version is not null && engine.Support?.Refusal(engine.Identifier, version) is { } refusal ? new PromptFailure { Kind = PromptFailureKind.ToolMissing, Message = refusal, Code = "unsupported_version", IsRetryable = false } : null;
        status = status with { IsInstalled = true, Path = path, Version = version, Failure = failure };

        if (route.ApiKey is not null)
        {
            return status with { IsSignedIn = true };
        }

        try
        {
            if (definition.CreateAccount() is not { } account)
            {
                return status;
            }

            PromptAccount? signedIn = definition.MissingAccount() is null ? await account.Read(cancellation) : null;

            return status with { IsSignedIn = signedIn is not null, Account = signedIn };
        }
        catch (PromptException exception)
        {
            return status with { Failure = failure ?? exception.Failure };
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptWindow>> GetWindows(PromptSetup setup, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        PromptEnvironment environment = Environment;
        PromptSetup asked = AskingOnly(setup);
        IProviderDefinition definition = definitions.Create(asked, environment);
        definition.Check();
        definition.CheckAccountFolder();
        PromptHelperRoute route = Route(definition, asked, definition.Taken, environment);
        return route.ApiKey is null ? await route.Service.Engine.GetWindows(cancellation).Reported(default, cancellation) : [];
    }

    // A question about the tool needs no model, which a setup for local models has to name to be run.
    private PromptSetup AskingOnly(PromptSetup setup)
        => setup is LocalSetup { Model: null, Models: null } local ? local with { Model = "none" } : setup;

    // What is stored of a session that is just being closed is only complete once it is.
    private async Task<PromptSessionLink> Linked(string id, CancellationToken cancellation)
    {
        if (!Guid.TryParse(id, out Guid guid))
        {
            throw PromptException.NotStored(id);
        }

        await store.Locks.Settle(guid, cancellation);
        return await store.Find(guid, cancellation) ?? throw PromptException.NotStored(id);
    }

    private IPromptToolService ServiceOf(PromptSessionLink link)
        => Route(link.Setup ?? throw Unreadable(link.Id.ToString("N")), link.FromEnvironment).Service;

    private PromptException Unreadable(string id)
        => new(PromptFailureKind.Configuration, $"The session {id} was stored without the setup it needs to be loaded, so it cannot be loaded or deleted by its identifier.", "missing_setup");

    private PromptHelperRoute Route(PromptSetup setup, PromptEnvironmentParts? taken)
    {
        PromptEnvironment environment = Environment;
        IProviderDefinition definition = definitions.Create(setup, environment);

        if (taken is null)
        {
            definition.Check();
            definition.CheckAccountFolder();
        }

        return Route(definition, setup, taken ?? definition.TakenByHelper, environment);
    }

    private PromptHelperRoute Route(IProviderDefinition definition, PromptSetup setup, PromptEnvironmentParts taken, PromptEnvironment environment)
    {
        PromptSetup given = definition.Filled(taken);
        return new PromptHelperRoute(Service(given, definitions.Create(given, environment)), setup, definition.KeyWith(taken), taken, definition.Missing(taken) ?? definition.MissingAccount() ?? definition.Problem());
    }

    private PromptToolService Service(PromptSetup setup, IProviderDefinition definition)
    {
        string key = definition.EngineKey;

        lock (gate)
        {
            if (!services.TryGetValue(key, out PromptToolService? service))
            {
                services[key] = service = new PromptToolService(engines?.Invoke(setup) ?? definition.CreateEngine(), store, opener, runner, time, Route, logger) { Places = places.Of(definition, () => Environment.PromptsOn(definition.LocalServer)) };
            }

            return service;
        }
    }

    // A session made for one piece of work is deleted with it, so one that is stored and not open was left by a program that ended before.
    private void SweepTemporary()
    {
        lock (gate)
        {
            swept ??= Task.Run(RemoveTemporary);
        }
    }

    private async Task RemoveTemporary()
    {
        try
        {
            foreach (PromptSessionLink link in (await store.List()).Links.Where(link => link.IsTemporary))
            {
                try
                {
                    await ServiceOf(link).Delete(link.Id.ToString("N"));
                }
                catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.WrongState)
                {
                    // It is at work.
                }
                catch (Exception exception)
                {
                    log.StorageProblem(link.Id.ToString("N"), $"A session left by a program that ended could not be removed: {exception.Message}");
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.StorageProblem(string.Empty, $"The stored sessions could not be read: {exception.Message}");
        }
    }
}
