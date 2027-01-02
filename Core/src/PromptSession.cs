namespace Markwardt.LiveAi;

/// <summary>
/// A conversation with an AI that keeps its context from one prompt to the next, with a state (<see cref="State" />) and events for everything it does (<see cref="Watch" />, <see cref="Events" />), that takes input at any time (<see cref="Send" />) and answers requests (<see cref="Request" />), and that <see cref="IPrompter" /> can resume later from its <see cref="Id" />. Its settings (<see cref="Configuration" />) can be changed at any time and are taken when the next prompt starts.
/// </summary>
/// <remarks>
/// A session keeps a process of its tool, so close it when done. <see cref="IAsyncDisposable.DisposeAsync" /> stops the work that runs at once, drops the input that waits, and completes when everything is cleaned up, which is a matter of seconds at most. <see cref="IDisposable.Dispose" /> does the same without waiting for it. To let the work end first, use <see cref="Finish" />. All can be called more than once and together. What is asked of the session afterwards, or still runs when it is stopped, fails as <see cref="PromptFailureKind.Disposed" />.
/// </remarks>
public interface IPromptSession : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// Gets the identifier the library gave the session (a GUID in text form, without hyphens), which <see cref="IPrompter" /> loads it from.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Gets which provider the session runs on (Claude Code, Codex or local models), which is what the type of the setup it was created with chose.
    /// </summary>
    PromptProvider Provider { get; }

    /// <summary>
    /// Gets the full path of the workspace: the folder the session works in, which is never absent. It is the one given when the session was created or last moved (see <see cref="Move" />), or, when none was given, a folder the library made for the session in its data folder, named after the session, so the files the AI writes there are kept. It is stored with the session and comes back with it. The tool runs in this folder, so it finds the instruction files of the project (such as <c>CLAUDE.md</c> and <c>AGENTS.md</c>) the way it does when you start it there yourself, and the AI's file tools take relative paths relative to it.
    /// </summary>
    string WorkspacePath { get; }

    /// <summary>
    /// Gets the files of the session as the AI's file tools see them, which a caller reads from and writes to with the same paths: the workspace (see <see cref="WorkspacePath" />) for relative paths, with two more places at the top level, named by <see cref="PromptStorageNames" />. The session storage (<see cref="PromptStorageNames.Session" />, <c>.liveai-session</c>) is for the life of this object of the session: it starts empty, nothing in it is stored with the session, and it is lost when the session is disposed. It keeps its data in memory up to the limit of <see cref="IPromptSessionConfiguration.Storage" /> and moves the rest to files in the background, which neither the caller nor the AI sees. The temporary folder (<see cref="PromptStorageNames.Temp" />, <c>.liveai-temp</c>) is a real folder outside the workspace, in the data folder, which commands find in <c>LIVEAI_TEMP</c>: what was not used for the retention (30 minutes by default) is removed, the library puts what the AI downloads there, and it ends with the session. Both are where to put data for the AI and where to find what the AI makes (images, say) without touching the workspace, in which the library makes nothing. A helper the AI starts with <c>delegate</c> and a request in a fork share both, and a branch gets its own. Paths outside the workspace are refused unless <see cref="IPromptSessionConfiguration.IsSystemAccessAllowed" /> is on, as for the AI, and while <see cref="IPromptSessionConfiguration.IsWorkspaceWriteAllowed" /> is off it writes only to those two places. The store stays valid when the configuration or the workspace changes.
    /// </summary>
    IStore Workspace { get; }

    /// <summary>
    /// Gets what the session has used since this object was made, added up from the usage the tool reported for each prompt. A session loaded in another process starts at zero, and so does a branch.
    /// </summary>
    PromptUsage Usage { get; }

    /// <summary>
    /// Gets what the session is doing: <see cref="PromptSessionState.Waiting" /> for input, <see cref="PromptSessionState.Working" /> on input it was given, or <see cref="PromptSessionState.Responding" /> to a direct request. Input that is given in the last waits for the work after the request.
    /// </summary>
    PromptSessionState State { get; }

    /// <summary>
    /// Gets the settings of the session that are stored with it: the capability and effort, the shell, system access, web and image generation switches and the instructions. Read them here and assign to them whenever you like (<see cref="Apply" /> sets several at once); they are taken together when the next prompt starts (see <see cref="IPromptSessionConfiguration" />).
    /// </summary>
    IPromptSessionConfiguration Configuration { get; }

    /// <summary>
    /// Gets what the application plugs into this session object: its tools, the external MCP servers and the function that answers the AI's questions. None of it is stored, so a loaded session starts with none and the application sets them again (see <see cref="IPromptSessionTransientConfiguration" />).
    /// </summary>
    IPromptSessionTransientConfiguration Transient { get; }

    /// <summary>
    /// Gets the model the session runs on, with its effort and other settings, or <see langword="null" /> until a prompt has chosen one, also after a load and after a move to another provider. A <see cref="PromptModelEvent" /> reports a change.
    /// </summary>
    PromptRunning? Model { get; }

    /// <summary>
    /// Gets the work that was cut off when the application last ended or closed the session, or <see langword="null" /> when the latest work had ended by itself. It is told after a load (<see cref="IPrompter.Load" />), also after another one, until the next prompt starts. Go on with it with <see cref="Continue" />.
    /// </summary>
    PromptUnfinishedWork? Unfinished { get; }

    /// <summary>
    /// Changes several settings together, those of <see cref="Configuration" /> and of <see cref="Transient" />. All of them are checked first, so when one is not allowed nothing has changed; no prompt starts with some of them only.
    /// </summary>
    /// <param name="options">The settings. What is <see langword="null" /> stays as it is, and a collection replaces the one there is.</param>
    /// <exception cref="ArgumentException">Something in them is not allowed, as it is not where it is set by itself.</exception>
    /// <exception cref="PromptException">The result would allow a shell while the workspace is not to be changed (<see cref="PromptFailureKind.Configuration" />), or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    void Apply(PromptSessionOptions options);

    /// <summary>
    /// Calls a watcher with everything that happens in the main conversation from now on, whoever asked for it: messages and their deltas, tool calls and results, usage, subscription windows, interruptions and failures, a <see cref="PromptStateEvent" /> whenever <see cref="State" /> changes and a <see cref="PromptModelEvent" /> whenever <see cref="Model" /> does. Nothing from before is repeated (<see cref="GetHistory" /> reads it), and what a request in a fork does is not part of it (<see cref="PromptRequestMode.Fork" />).
    /// </summary>
    /// <remarks>
    /// Each watcher is called with one event after the other, on a thread of its own and under no lock, so it may call the session, and one that throws is logged and still called with what follows. A call that changes something (<see cref="Request" />, <see cref="Compact" />, <see cref="Rewind" />, <see cref="Switch" />) returns when the watchers have been called with everything it caused, so a slow watcher delays it. Only a call that a watcher itself makes and waits for does not wait for that.
    /// </remarks>
    /// <param name="watcher">What is called with each event.</param>
    /// <returns>Ends the calls when disposed. Closing the session ends them too.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="watcher" /> is <see langword="null" />.</exception>
    IDisposable Watch(Action<PromptEvent> watcher);

    /// <summary>
    /// Waits until the watchers there are now have been called with everything that has happened so far, also once the session is closed, after which nothing more happens. A watcher that calls it does not wait, as it would wait for itself.
    /// </summary>
    /// <param name="cancellation">Ends the wait early, without an exception.</param>
    /// <returns>A task that completes when the watchers have been called.</returns>
    Task Delivered(CancellationToken cancellation = default);

    /// <summary>
    /// Gives the same events as <see cref="Watch" />, in the same order, to be read in a loop at the pace of the caller. It has every event from this call on, and ends when the session is closed. No request waits for it to be read.
    /// </summary>
    /// <param name="cancellation">Cancels the reading.</param>
    /// <returns>The events, to be read once. They are kept until they are read or the reading is ended.</returns>
    IAsyncEnumerable<PromptEvent> Events(CancellationToken cancellation = default);

    /// <summary>
    /// Sends a prompt, waits for the AI to finish it and returns its answer. Where and when it runs depends on <see cref="PromptRequestOptions.Mode" />: by default it needs the session to be waiting and fails as <see cref="PromptFailureKind.WrongState" /> otherwise. Prompts asked of a session wait until it is free, because a provider's session cannot take two at once. What the AI does while it works (its messages, tool calls, usage) shows in the events (<see cref="Watch" />) for a request in the main conversation. The extension methods that write the input from a type or read the answer into one (<see cref="PromptSessionExtensions" />) are built on this.
    /// </summary>
    /// <param name="input">The prompt.</param>
    /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults.</param>
    /// <param name="cancellation">Ends the work in progress.</param>
    /// <returns>Without a schema (<see cref="PromptRequestOptions.Schema" />) everything the AI wrote, one message after another; with one the answer alone, the last message, as JSON text.</returns>
    /// <exception cref="ArgumentException">The schema is not one whose root is an object, the allowed values do not fit it, there are too many or too large files, or a text file is too large or not valid UTF-8.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A value of <paramref name="options" /> is not allowed (an undefined enum value).</exception>
    /// <exception cref="PromptException">The AI or its tool failed, for the reason its <see cref="PromptException.Failure" /> gives, or the request was interrupted (<see cref="PromptFailureKind.Interrupted" />); what the AI had written until then is in <see cref="PromptException.Output" />. Or no answer follows the schema (<see cref="PromptFailureKind.InvalidOutput" />), a file is of a type that the provider cannot be shown and that is not text (<see cref="PromptFailureKind.Unsupported" />), the mode needs a state the session is not in (<see cref="PromptFailureKind.WrongState" />), or the session is closed (<see cref="PromptFailureKind.Disposed" />), also while the request runs.</exception>
    Task<string> Request(string input, PromptRequestOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Starts a prompt like <see cref="Request" />, which is the short form of this, and returns at once with a handle that has its events, its end and what it used. When this returns the session has taken the prompt on: a session that was waiting is <see cref="PromptSessionState.Responding" />.
    /// </summary>
    /// <param name="input">The prompt.</param>
    /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults.</param>
    /// <returns>The work. What goes wrong once it has begun is in its <see cref="IPromptWork.Result" />.</returns>
    /// <exception cref="ArgumentException">As for <see cref="Request" />.</exception>
    /// <exception cref="PromptException">The prompt cannot be taken on: the mode needs a state the session is not in (<see cref="PromptFailureKind.WrongState" />), a file cannot be given to the provider (<see cref="PromptFailureKind.Unsupported" />), or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    IPromptWork Start(string input, PromptRequestOptions? options = null);

    /// <summary>
    /// Goes on with the work in <see cref="Unfinished" />: the AI is given its input again, with a note that the application ended meanwhile and that it is to see first what is done already.
    /// </summary>
    /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults. The attachments, notes and schema of the work are not stored, so give those it still needs.</param>
    /// <returns>The work, as for <see cref="Start" />.</returns>
    /// <exception cref="PromptException">No work was cut off (<see cref="PromptFailureKind.WrongState" />, <c>nothing_unfinished</c>), or as for <see cref="Start" />.</exception>
    IPromptWork Continue(PromptRequestOptions? options = null);

    /// <summary>
    /// Gives the AI input without waiting for an answer, at any time. What the AI does with it shows in the events of the session. The input reaches the AI immediately and is taken into the work it is doing, when its tool can take input in the middle of work (all of them can); otherwise it waits and the AI gets it when the work ends, which also happens when the work is interrupted or fails before the AI took it. While the session is responding to a direct request the input waits for the work after it, so a tool of that request can send some too. To get an answer back for a particular input use <see cref="Request" />, in one of the modes of <see cref="PromptRequestMode" />.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="options">The files, the notes and the model that go with the input, or <see langword="null" /> for none. A <see cref="PromptRequestOptions" /> is accepted, but its schema and mode are not used.</param>
    /// <param name="cancellation">Cancels the delivery.</param>
    /// <returns>A task that completes when the input was written to the running AI process, or was queued for the next work, which is before the AI acts on it.</returns>
    /// <exception cref="PromptException">A file is of a type that the provider cannot be shown and that is not text (<see cref="PromptFailureKind.Unsupported" />), the input has a model or an effort of its own and would join running work (<see cref="PromptFailureKind.WrongState" />), or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    /// <exception cref="ArgumentException">The note is blank, there are too many or too large files, or a text file is too large or not valid UTF-8.</exception>
    Task Send(string input, PromptSendOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Stops the prompt that is running without cancelling it: the AI stops where it is, a <see cref="PromptInterruptedEvent" /> is reported, the request that waits for it fails as <see cref="PromptFailureKind.Interrupted" /> with what was written until then, and the conversation goes on with the next prompt, so the AI can be corrected. The kept process is asked to stop and stays alive, and the next prompt goes on in the same conversation. Running tool calls and background tasks are stopped, which the next prompt tells the AI, and input the AI had not taken yet runs as the next work. A compaction that is running (<see cref="Compact" />) is stopped the same way. When the tool has not stopped within 10 seconds, or cannot be asked yet because the conversation is still being opened, its process is ended, and the next prompt continues the conversation in a new one; what the AI had written of the turn may then be missing from the stored conversation. To change course without stopping the AI, give it more input with <see cref="Send" />.
    /// </summary>
    /// <param name="cancellation">Cancels the request to stop.</param>
    /// <returns><see langword="true" /> if a prompt or a compaction was running, and <see langword="false" /> if the session was idle.</returns>
    /// <exception cref="PromptException">The session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    Task<bool> Interrupt(CancellationToken cancellation = default);

    /// <summary>
    /// Stops everything: the prompt or compaction that runs, as <see cref="Interrupt" /> does, and also work that is just starting, requests in forks, input and requests that wait, which are dropped, and the commands and background tasks of the AI, with what commands left running. The requests end as <see cref="PromptFailureKind.Interrupted" />. The conversation goes on with the next prompt. What is given to the session while it stops waits until it has.
    /// </summary>
    /// <param name="deadline">How long the tool has to stop by itself before its process is ended, or <see langword="null" /> for 10 seconds.</param>
    /// <param name="cancellation">Ends the wait. What was stopped stays so.</param>
    /// <returns>A task that completes when the session is idle.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The deadline is negative.</exception>
    /// <exception cref="PromptException">The session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    Task Stop(TimeSpan? deadline = null, CancellationToken cancellation = default);

    /// <summary>
    /// Lets the AI's file tools read a folder outside the workspace without being able to change anything in it, from this moment, also in the prompt that is running, until the result is disposed. It works whether or not the session allows access outside the workspace, in which case it also takes writing there away; links that lead out of the folder are not followed. It is not stored with the session, helpers the AI delegates to have it too, and the shell is not confined by it. The AI is not told of it: say in a prompt where the folder is.
    /// </summary>
    /// <param name="folder">The existing folder.</param>
    /// <returns>Ends the access when disposed.</returns>
    /// <exception cref="PromptException">The folder does not exist (<see cref="PromptFailureKind.NotFound" />), or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    IDisposable GrantReadAccess(string folder);

    /// <summary>
    /// Branches the conversation: makes a new session, with an identifier of its own, that starts with the conversation of this one and then goes its own way, so two approaches can be tried from the same point. It waits for the prompt that is running, if any, so the branch starts after it, unless <see cref="PromptForkOptions.SkipRunning" /> leaves that one out. The branch has the configuration this session has now (including the tools and the switches), the same API key, and an empty session storage and temporary folder of its own. What is not stored with a session, such as the tools, is copied into lists of its own. A session that has had no prompt yet has nothing to branch from, and the branch is simply a new session with the same configuration. This session is not changed.
    /// </summary>
    /// <param name="options">Where to branch and where the branch works, or <see langword="null" /> for the whole conversation in the same workspace.</param>
    /// <param name="cancellation">Cancels the branching.</param>
    /// <returns>The new session, which the caller disposes.</returns>
    /// <exception cref="PromptException">The provider's conversation, or the exchange at <see cref="PromptForkOptions.At" />, is gone or is the one that is left out (<see cref="PromptFailureKind.NotFound" />), the workspace folder does not exist (<see cref="PromptFailureKind.WorkspaceMissing" />), the provider cannot branch there (<see cref="PromptFailureKind.Unsupported" />) or failed to, or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    Task<IPromptSession> Fork(PromptForkOptions? options = null, CancellationToken cancellation = default);

    /// <summary>
    /// Takes the conversation back to the end of the exchange that an entry of its history belongs to, so that what came after is no longer part of it and the next prompt continues from there. The session keeps its identifier. The provider's own record of the conversation is not changed: the session continues in a branch of it, and the later exchanges stay in the original, which the tool still lists, until the session is deleted or the tool's own storage is cleaned. It waits for the prompt that is running.
    /// </summary>
    /// <param name="to">The place of an entry of the history (<see cref="PromptHistoryEntry.Point" />), as <see cref="GetHistory" /> returned it.</param>
    /// <param name="cancellation">Cancels the rewind.</param>
    /// <returns>A task that completes once the session continues from the entry.</returns>
    /// <exception cref="PromptException">The session has no conversation or no exchange at that entry (<see cref="PromptFailureKind.NotFound" />), the provider cannot branch there (<see cref="PromptFailureKind.Unsupported" />) or failed to, or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    Task Rewind(PromptHistoryPoint to, CancellationToken cancellation = default);

    /// <summary>
    /// Moves the session to another workspace folder and keeps its conversation, doing whatever the tool needs for that (Claude Code keeps a conversation with the folder it ran in, so its conversation is copied to the new folder). The session keeps its identifier and its other settings, a folder the caller gave is never touched, and the next prompt runs in the new folder. The folder the library made for the session is deleted when the session moves to another one, and made again (empty) when the session is moved back with <see langword="null" />. It waits for the prompt that is running and ends a kept process.
    /// </summary>
    /// <param name="workspacePath">The existing folder on disk that becomes the session's workspace (see <see cref="WorkspacePath" />) and that the tool runs in, or <see langword="null" /> for the folder the library makes for the session in its data folder.</param>
    /// <param name="cancellation">Cancels the move.</param>
    /// <returns>A task that completes once the session is moved.</returns>
    /// <exception cref="PromptException">The folder does not exist (<see cref="PromptFailureKind.WorkspaceMissing" />), the tool could not bring the conversation along, or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    Task Move(string? workspacePath, CancellationToken cancellation = default);

    /// <summary>
    /// Moves the session to another provider, keeping its identifier, workspace, tools and settings, such as when a usage limit is reached. The new provider starts a conversation of its own, and its first prompt carries the history within a budget, marked as history; the whole of it is in the session storage as <c>history.md</c>. Returning to a provider the session ran on resumes that conversation and hands over only what happened since. A model or effort level asked for by name becomes the general choice. Thinking, the prompt cache and earlier attachments are not carried over. A setup of the current provider and account only changes the key or address, and keeps the conversation. A key the setup lacks is the one of the environment, if it has one. The workspace of the setup is ignored.
    /// </summary>
    /// <param name="setup">The provider to run on from now.</param>
    /// <param name="cancellation">Cancels the move.</param>
    /// <returns>A task that completes once the session runs on the provider.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="PromptException">The setup cannot be run (<see cref="PromptFailureKind.Configuration" />), the session is not waiting or a background task of it runs (<see cref="PromptFailureKind.WrongState" />), or the session is closed (<see cref="PromptFailureKind.Disposed" />). The account the setup names has to have been signed in to, or it is <see cref="PromptFailureKind.Authentication" /> (<c>missing_account</c>).</exception>
    Task Switch(PromptSetup setup, CancellationToken cancellation = default);

    /// <summary>
    /// Makes the tool shorten the conversation to a summary, which frees room in the context window of a long one. It waits for the prompt that is running, and the process the session keeps is used. The compacted conversation is the one the session continues with. <see cref="Interrupt" /> stops it: the call then returns normally and a <see cref="PromptInterruptedEvent" /> is reported.
    /// </summary>
    /// <param name="cancellation">Cancels the compaction.</param>
    /// <returns>A task that completes once the conversation is compacted.</returns>
    /// <exception cref="PromptException">The tool could not compact the conversation (it is too short, for one), the provider cannot (<see cref="PromptFailureKind.Unsupported" />), or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    Task Compact(CancellationToken cancellation = default);

    /// <summary>
    /// Reads how much of the context window of the model the conversation fills now, which the tool's own instructions and tool descriptions count in, so that a caller can compact before a long conversation overflows. It waits for the prompt that is running. Before the first prompt of a Codex conversation it reports no tokens, and the size is not known.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The size of the conversation and of the window.</returns>
    /// <exception cref="PromptException">The tool did not report it, the provider cannot (<see cref="PromptFailureKind.Unsupported" />), or the session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    Task<PromptContext> GetContext(CancellationToken cancellation = default);

    /// <summary>
    /// Reads the conversation of the session as the provider stored it, newest entry first and from the end of the stored file, so taking only the first few entries of a long conversation reads little of it: the prompts, what the AI wrote, and its tool calls and their results. Prompts that were folded with their text files or shown with images appear as the provider stored them. It is empty for a session that has had no prompt, and it also includes what is stored for the point a branch was made from. Notes of the application and what a tool writes in the name of the user are left out. Cut it with the usual operators (<c>Take</c>), and with <see cref="PromptHistoryExtensions.NewerThan" /> to watch it grow from a <see cref="PromptHistoryPoint" /> that was seen before.
    /// </summary>
    /// <param name="before">The place to page back from: only entries older than it are given, and the reading starts there. <see langword="null" /> starts at the newest entry.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The entries, newest first, read as they are enumerated. Enumerating throws <see cref="PromptException" /> when the provider's conversation is stored but cannot be read.</returns>
    /// <exception cref="PromptException">The session is closed (<see cref="PromptFailureKind.Disposed" />).</exception>
    IAsyncEnumerable<PromptHistoryEntry> GetHistory(PromptHistoryPoint? before = null, CancellationToken cancellation = default);

    /// <summary>
    /// Closes the session when its work has ended: the prompt that runs, the input that waits and the requests and other calls made before this one. From the call on nothing else is taken. Background tasks are not waited for and start no more work; they end with the session. Do not await it in a tool of the session, as the work that waits for the tool would never end.
    /// </summary>
    /// <param name="cancellation">Ends the wait. The session is not closed then, but takes nothing more either: dispose it.</param>
    /// <returns>A task that completes when everything is cleaned up, as that of <see cref="IAsyncDisposable.DisposeAsync" /> does.</returns>
    Task Finish(CancellationToken cancellation = default);
}

/// <summary>
/// Conveniences for <see cref="IPromptSession" />: input written from a type, an answer read into one, and a token without options. Those that take a <see cref="JsonTypeInfo{T}" /> work in a trimmed application and with native AOT.
/// </summary>
public static class PromptSessionExtensions
{
    extension(IPromptSession session)
    {
        /// <summary>
        /// Sends a prompt and waits for the answer, like <see cref="IPromptSession.Request" /> with the session's defaults.
        /// </summary>
        /// <param name="input">The prompt.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>Everything the AI wrote, one message after another.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />.</exception>
        public Task<string> Request(string input, CancellationToken cancellation)
            => session.Request(input, null, cancellation);

        /// <summary>
        /// Sends a prompt and waits for the AI's structured answer, a <typeparamref name="TOutput" /> that the AI is made to write as JSON.
        /// </summary>
        /// <typeparam name="TOutput">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="input">The prompt.</param>
        /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults. Its schema is replaced by the one of the type.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />. The kind is <see cref="PromptFailureKind.InvalidOutput" /> when the AI wrote no answer, or one that still did not follow the schema of the type after two corrections, or is not a <typeparamref name="TOutput" />.</exception>
        [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
        [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
        [OverloadResolutionPriority(1)]
        public Task<TOutput> Request<TOutput>(string input, PromptRequestOptions? options = null, CancellationToken cancellation = default)
            => session.Answer(input, PromptJson.Reflected<TOutput>(), options, cancellation);

        /// <summary>
        /// Sends a prompt and waits for the AI's structured answer, a <typeparamref name="TOutput" /> that the AI is made to write as JSON.
        /// </summary>
        /// <typeparam name="TOutput">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="input">The prompt.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />. The kind is <see cref="PromptFailureKind.InvalidOutput" /> when the AI wrote no answer, or one that still did not follow the schema of the type after two corrections, or is not a <typeparamref name="TOutput" />.</exception>
        [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
        [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
        public Task<TOutput> Request<TOutput>(string input, CancellationToken cancellation)
            => session.Request<TOutput>(input, null, cancellation);

        /// <summary>
        /// Sends a typed input and waits for the AI's structured answer, a <typeparamref name="TOutput" /> that the AI is made to write as JSON.
        /// </summary>
        /// <typeparam name="TInput">The type of the input.</typeparam>
        /// <typeparam name="TOutput">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="input">The prompt, written as JSON; it should carry its own instruction, a <c>Task</c> property for example. A string is the prompt itself.</param>
        /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults. Its schema is replaced by the one of the type.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />. The kind is <see cref="PromptFailureKind.InvalidOutput" /> when the AI wrote no answer, or one that still did not follow the schema of the type after two corrections, or is not a <typeparamref name="TOutput" />.</exception>
        [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
        [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
        public Task<TOutput> Request<TInput, TOutput>(TInput input, PromptRequestOptions? options = null, CancellationToken cancellation = default)
            where TInput : notnull
            => session.Answer(PromptJson.Serialize(input), PromptJson.Reflected<TOutput>(), options, cancellation);

        /// <summary>
        /// Sends a typed input and waits for the AI's structured answer, a <typeparamref name="TOutput" /> that the AI is made to write as JSON.
        /// </summary>
        /// <typeparam name="TInput">The type of the input.</typeparam>
        /// <typeparam name="TOutput">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="input">The prompt, written as JSON; it should carry its own instruction, a <c>Task</c> property for example. A string is the prompt itself.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />. The kind is <see cref="PromptFailureKind.InvalidOutput" /> when the AI wrote no answer, or one that still did not follow the schema of the type after two corrections, or is not a <typeparamref name="TOutput" />.</exception>
        [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
        [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
        public Task<TOutput> Request<TInput, TOutput>(TInput input, CancellationToken cancellation)
            where TInput : notnull
            => session.Request<TInput, TOutput>(input, null, cancellation);

        /// <summary>
        /// Sends a prompt and waits for the AI's structured answer, a <typeparamref name="TOutput" /> that the AI is made to write as JSON, read by generated code.
        /// </summary>
        /// <typeparam name="TOutput">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="input">The prompt.</param>
        /// <param name="outputType">How the answer is read. Of the generated code only the members of the type are used, not the options it was generated with, so the schema is the same as by reflection.</param>
        /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults. Its schema is replaced by the one of the type.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />. The kind is <see cref="PromptFailureKind.InvalidOutput" /> when the AI wrote no answer, or one that still did not follow the schema of the type after two corrections, or is not a <typeparamref name="TOutput" />.</exception>
        public Task<TOutput> Request<TOutput>(string input, JsonTypeInfo<TOutput> outputType, PromptRequestOptions? options = null, CancellationToken cancellation = default)
            => session.Answer(input, PromptJson.Unified(outputType), options, cancellation);

        /// <summary>
        /// Sends a prompt and waits for the AI's structured answer, a <typeparamref name="TOutput" /> that the AI is made to write as JSON, read by generated code.
        /// </summary>
        /// <typeparam name="TOutput">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="input">The prompt.</param>
        /// <param name="outputType">How the answer is read. Of the generated code only the members of the type are used, not the options it was generated with, so the schema is the same as by reflection.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />. The kind is <see cref="PromptFailureKind.InvalidOutput" /> when the AI wrote no answer, or one that still did not follow the schema of the type after two corrections, or is not a <typeparamref name="TOutput" />.</exception>
        public Task<TOutput> Request<TOutput>(string input, JsonTypeInfo<TOutput> outputType, CancellationToken cancellation)
            => session.Request(input, outputType, null, cancellation);

        /// <summary>
        /// Sends a typed input and waits for the AI's structured answer, a <typeparamref name="TOutput" /> that the AI is made to write as JSON, both by generated code.
        /// </summary>
        /// <typeparam name="TInput">The type of the input.</typeparam>
        /// <typeparam name="TOutput">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="input">The prompt, written as JSON; it should carry its own instruction, a <c>Task</c> property for example. A string is the prompt itself.</param>
        /// <param name="inputType">How the input is written.</param>
        /// <param name="outputType">How the answer is read. Of the generated code only the members of the type are used, not the options it was generated with, so the schema is the same as by reflection.</param>
        /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults. Its schema is replaced by the one of the type.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />. The kind is <see cref="PromptFailureKind.InvalidOutput" /> when the AI wrote no answer, or one that still did not follow the schema of the type after two corrections, or is not a <typeparamref name="TOutput" />.</exception>
        public Task<TOutput> Request<TInput, TOutput>(TInput input, JsonTypeInfo<TInput> inputType, JsonTypeInfo<TOutput> outputType, PromptRequestOptions? options = null, CancellationToken cancellation = default)
            where TInput : notnull
            => session.Answer(PromptJson.Serialize(input, inputType), PromptJson.Unified(outputType), options, cancellation);

        /// <summary>
        /// Sends a typed input and waits for the AI's structured answer, a <typeparamref name="TOutput" /> that the AI is made to write as JSON, both by generated code.
        /// </summary>
        /// <typeparam name="TInput">The type of the input.</typeparam>
        /// <typeparam name="TOutput">The type of the answer. A type that is not written as a JSON object (a string, a number, a list, an enumeration) is asked for in an object with one property and unwrapped again, because the AI tools require an object.</typeparam>
        /// <param name="input">The prompt, written as JSON; it should carry its own instruction, a <c>Task</c> property for example. A string is the prompt itself.</param>
        /// <param name="inputType">How the input is written.</param>
        /// <param name="outputType">How the answer is read. Of the generated code only the members of the type are used, not the options it was generated with, so the schema is the same as by reflection.</param>
        /// <param name="cancellation">Ends the work in progress.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Request" />. The kind is <see cref="PromptFailureKind.InvalidOutput" /> when the AI wrote no answer, or one that still did not follow the schema of the type after two corrections, or is not a <typeparamref name="TOutput" />.</exception>
        public Task<TOutput> Request<TInput, TOutput>(TInput input, JsonTypeInfo<TInput> inputType, JsonTypeInfo<TOutput> outputType, CancellationToken cancellation)
            where TInput : notnull
            => session.Request(input, inputType, outputType, null, cancellation);

        /// <summary>
        /// Gives the AI input without waiting for an answer, like <see cref="IPromptSession.Send" /> with nothing beside it.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="cancellation">Cancels the delivery.</param>
        /// <returns>A task that completes as for <see cref="IPromptSession.Send" />.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Send" />.</exception>
        public Task Send(string input, CancellationToken cancellation)
            => session.Send(input, null, cancellation);

        /// <summary>
        /// Gives the AI typed input without waiting for an answer.
        /// </summary>
        /// <typeparam name="TInput">The type of the input.</typeparam>
        /// <param name="input">The input, written as JSON; it should carry its own instruction, a <c>Task</c> property for example. A string is the input itself.</param>
        /// <param name="options">The files and the notes that go with the input, or <see langword="null" /> for none.</param>
        /// <param name="cancellation">Cancels the delivery.</param>
        /// <returns>A task that completes as for <see cref="IPromptSession.Send" />.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Send" />.</exception>
        [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
        [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
        [OverloadResolutionPriority(1)]
        public Task Send<TInput>(TInput input, PromptSendOptions? options = null, CancellationToken cancellation = default)
            where TInput : notnull
            => session.Send(PromptJson.Serialize(input), options, cancellation);

        /// <summary>
        /// Gives the AI typed input without waiting for an answer.
        /// </summary>
        /// <typeparam name="TInput">The type of the input.</typeparam>
        /// <param name="input">The input, written as JSON; it should carry its own instruction, a <c>Task</c> property for example. A string is the input itself.</param>
        /// <param name="cancellation">Cancels the delivery.</param>
        /// <returns>A task that completes as for <see cref="IPromptSession.Send" />.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Send" />.</exception>
        [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
        [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
        public Task Send<TInput>(TInput input, CancellationToken cancellation)
            where TInput : notnull
            => session.Send(PromptJson.Serialize(input), null, cancellation);

        /// <summary>
        /// Gives the AI typed input, written by generated code, without waiting for an answer.
        /// </summary>
        /// <typeparam name="TInput">The type of the input.</typeparam>
        /// <param name="input">The input, written as JSON; it should carry its own instruction, a <c>Task</c> property for example. A string is the input itself.</param>
        /// <param name="inputType">How the input is written.</param>
        /// <param name="options">The files and the notes that go with the input, or <see langword="null" /> for none.</param>
        /// <param name="cancellation">Cancels the delivery.</param>
        /// <returns>A task that completes as for <see cref="IPromptSession.Send" />.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Send" />.</exception>
        public Task Send<TInput>(TInput input, JsonTypeInfo<TInput> inputType, PromptSendOptions? options = null, CancellationToken cancellation = default)
            where TInput : notnull
            => session.Send(PromptJson.Serialize(input, inputType), options, cancellation);

        /// <summary>
        /// Gives the AI typed input, written by generated code, without waiting for an answer.
        /// </summary>
        /// <typeparam name="TInput">The type of the input.</typeparam>
        /// <param name="input">The input, written as JSON; it should carry its own instruction, a <c>Task</c> property for example. A string is the input itself.</param>
        /// <param name="inputType">How the input is written.</param>
        /// <param name="cancellation">Cancels the delivery.</param>
        /// <returns>A task that completes as for <see cref="IPromptSession.Send" />.</returns>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Send" />.</exception>
        public Task Send<TInput>(TInput input, JsonTypeInfo<TInput> inputType, CancellationToken cancellation)
            where TInput : notnull
            => session.Send(PromptJson.Serialize(input, inputType), null, cancellation);

        /// <summary>
        /// Starts a prompt whose answer is a <typeparamref name="TOutput" />, as <see cref="IPromptSession.Start" /> does.
        /// </summary>
        /// <typeparam name="TOutput">The type of the answer, as for the typed requests.</typeparam>
        /// <param name="input">The prompt.</param>
        /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults. Its schema is replaced by the one of the type.</param>
        /// <returns>The work, whose result has the answer. One that is not a <typeparamref name="TOutput" /> is a failure of the kind <see cref="PromptFailureKind.InvalidOutput" />.</returns>
        /// <exception cref="ArgumentException">As for <see cref="IPromptSession.Start" />.</exception>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Start" />.</exception>
        [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
        [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
        public IPromptWork<TOutput> Start<TOutput>(string input, PromptRequestOptions? options = null)
            => session.Typed(input, PromptJson.Reflected<TOutput>(), options);

        /// <summary>
        /// Starts a prompt whose answer is a <typeparamref name="TOutput" />, read by generated code, as <see cref="IPromptSession.Start" /> does.
        /// </summary>
        /// <typeparam name="TOutput">The type of the answer, as for the typed requests.</typeparam>
        /// <param name="input">The prompt.</param>
        /// <param name="outputType">How the answer is read, as for the typed requests.</param>
        /// <param name="options">How to run it, or <see langword="null" /> for the session's defaults. Its schema is replaced by the one of the type.</param>
        /// <returns>The work, whose result has the answer. One that is not a <typeparamref name="TOutput" /> is a failure of the kind <see cref="PromptFailureKind.InvalidOutput" />.</returns>
        /// <exception cref="ArgumentException">As for <see cref="IPromptSession.Start" />.</exception>
        /// <exception cref="PromptException">As for <see cref="IPromptSession.Start" />.</exception>
        public IPromptWork<TOutput> Start<TOutput>(string input, JsonTypeInfo<TOutput> outputType, PromptRequestOptions? options = null)
            => session.Typed(input, PromptJson.Unified(outputType), options);

        private IPromptWork<TOutput> Typed<TOutput>(string input, JsonTypeInfo<TOutput> type, PromptRequestOptions? options)
        {
            (JsonElement schema, bool wrapped) = PromptJson.Output(type);
            IPromptWork work = session.Start(input, (options ?? new()) with { Schema = schema, AllowedValues = PromptJson.Placed(options?.AllowedValues, wrapped) });
            return new TypedPromptWork<TOutput>(work, type, wrapped);
        }

        private async Task<TOutput> Answer<TOutput>(string input, JsonTypeInfo<TOutput> type, PromptRequestOptions? options, CancellationToken cancellation)
        {
            (JsonElement schema, bool wrapped) = PromptJson.Output(type);
            string answer = await session.Request(input, (options ?? new()) with { Schema = schema, AllowedValues = PromptJson.Placed(options?.AllowedValues, wrapped) }, cancellation);
            return PromptJson.Deserialize(answer.Length > 0 ? [answer] : [], wrapped, type);
        }
    }
}
