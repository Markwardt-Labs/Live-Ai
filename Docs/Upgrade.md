# Upgrading

What an application has to change for a new major version. Nothing old is kept beside its replacement.

## From 3.0 to 4.0

- **Capability of an image request:** `PromptImageRequest.Capability` is a `PromptImageCapability?`, `Fast` or `Strong`, not a `PromptCapability?`. Use `Fast` where you had `Fast` or `Balanced`, and `Strong` where you had `Strong` or `Max`. Without one a generator now uses the fast model.
- **Stable Diffusion models:** `LocalImageSetup.Models` is a `PromptImageModels`, with `Fast` and `Strong` in place of four names. In JSON, `models` has `fast` and `strong`; drop `balanced` and `max`.
- **OpenAI models:** `Fast` is the newest Flare model, not the discontinued mini one. `OpenAiImageSetup` can name `Models` and a `BaseUrl`.
- **Image model list:** `prompter.ListModels(imageSetup)` gives `PromptImageModel`s in place of names; the name is their `Id`. `FakePrompter.ImageModels` gives them too.
- **Own implementations of the interfaces:** `IPromptSessionConfiguration.IsImageEditingAllowed`, `IPromptSessionTransientConfiguration.ImageGeneration`, `IPromptSession.Delivered` and `IPromptAccounts.Adopt` are new.
- **Removed helpers:** one taken out of `Configuration.Helpers` while a prompt runs is refused at once, where that prompt could still use it.
- **Forgetting an account:** `Forget` refuses, with an `ArgumentException`, a folder that holds your home folder or the machine's sign-in, also through links anywhere in its path.
- **An image model that is gone** fails as `Configuration` with the code `missing_model`, not as `InvalidRequest`, where the service says so.
- **Deleting an OpenCode session** succeeds when its conversation is gone already, or the tool is; the conversation is then left behind and that is logged.
- **Own image generators:** they keep working without editing. To be offered images, report `PromptImageFeatures.Editing` and read `PromptImageRequest.Images`.
- **Events:** helpers are now reported with `PromptHelperEvent`. A `switch` over the events gets a case it did not have.
- **File program:** with a `FileToolCommand`, folders are deleted by it too, so that a link on a mount that follows links is not gone into. A program of 3.0 does not fit and has to be replaced.
- **Local server commands:** one that ends before its server listens is no longer a failure at once; the server is still waited for five seconds.
- **Fakes:** `FakePrompter.Accounts` refuses local models with a `PromptException` (`Unsupported`), as the real one does, not with an `ArgumentException`. A mixed request also reports `PromptToolCallEvent` and `PromptToolResultEvent` of `respond`.

## From 2.2 or 2.3 to 3.0

The compiler finds what is under "What no longer compiles". It finds nothing of the rest, so read that.

### Before the first run

- **No way back:** sessions stored by any 2.x load, and are rewritten when they do. Older versions of the library cannot read them afterwards. The file as it was stays beside it in the `Sessions` folder, ending in `.v<n>.bak`.
- **Keys in environment variables** of the application (`ANTHROPIC_API_KEY`, `OPENAI_API_KEY`, `CODEX_API_KEY`, `ANTHROPIC_BASE_URL`, `CLAUDE_CODE_USE_BEDROCK` and the like) no longer reach the tools, which then run on their own sign-in. Give them as `ApiKey` and `BaseUrl` of the setup, or as `ClaudeApiKey`, `ClaudeBaseUrl`, `CodexApiKey` and `CodexBaseUrl` of the environment. Commands of the AI still have them.
- **Older tools are refused** (`ToolMissing`, code `unsupported_version`): Claude Code needs 2.1.355, Codex 0.147.0 and OpenCode 2.2.5.
- **Local sessions** stored without a model of their own, which the environment named, fail to load (`missing_setup`), and ones without a server of their own now run on `LocalSetup.DefaultServer`. Open both with `prompter.LoadOrCreate(id, new LocalSetup { Server = ..., Model = ... })`.

### What no longer compiles

#### Prompter and environment

`PromptEnvironment` holds facts of the machine only. What new sessions start with is given to each `Create`, so keep one `PromptSessionOptions` for it where the environment was set once.

| Before | Now |
| --- | --- |
| `Configuration.Capability` (2.2) | `Configuration.Model`. Reading gives a choice that can also be a name: the values are `Model.Capability` and `Effort.Effort`, the latter `null` for a named level |
| `prompter.Environment = environment` | `prompter.Reconfigure(environment)` |
| `new Prompter(...) { Environment = ... }` | `new Prompter(dataFolder, environment: environment)` |
| `Capability`, `Effort`, `Instructions`, `Storage` and `Is...Allowed` of `PromptEnvironment` | `Create(setup, new PromptSessionOptions { Model = ..., Effort = ..., ... })` |
| `Create(setup, cancellation)`, `Load(id, cancellation)` | `cancellation:`, as the options come before it |
| `PromptEnvironment.LocalSettings`, `LocalSetup.Overrides`, `PromptServerSettings` | `Server`, `Models` and `Contexts` of `LocalSetup` itself, or `Model` for one model; `LocalSetup.DefaultServer` |
| `ListModels(setup)` as a list | its `Models` |
| `LocalSetup.ListModels(server)` | `(await prompter.ListModels(new LocalSetup { Server = server })).Models`, of which the `Id` is the name |
| `LocalImageSetup.ListModels(server)` | `prompter.ListModels(new LocalImageSetup { Server = server })` |
| `LocalImageSetup.Models` | can be `null` |

#### Session

| Before | Now |
| --- | --- |
| `session.Subscribe(observer)`, as the session was an `IObservable<PromptEvent>` | `session.Watch(happened => ...)`, or `await foreach` over `session.Events()`, which ends with the session as `OnCompleted` did |
| `Request<T>(object)` | `Request<TInput, T>(input)`; with a string as before |
| `Send(object)` | compiles as `Send<TInput>(input)`, with the same result |
| `Request(object)` for an answer in text | write the object as JSON yourself and give that |
| `session.Descriptors`, `PromptDescriptorsEvent` | `session.Model`, `PromptModelEvent.Running`: a `PromptRunning` with `Provider`, `ModelId`, `ModelName`, `Effort` and `Settings`, or `null` before the first prompt. `Effort` is as the tool names it (`high`, not `High`) |
| `session.Fork(entry)`, `session.Fork(point)` | `session.Fork(new PromptForkOptions { At = entry.Point })` |
| `session.ForkFinished()` | `session.Fork(new PromptForkOptions { SkipRunning = true })` |
| `session.Rewind(entry)` | `session.Rewind(entry.Point)` |
| `GetHistory().OlderThan(point)` | `GetHistory(point)` |
| `GetHistory(cancellation)` | `GetHistory(cancellation: cancellation)` |
| `PromptStorageNames.Cache` (`.liveai-cache`) | `PromptStorageNames.Session`, or `Temp` for what may go after `Storage.Retention` |

#### Tools and questions

| Before | Now |
| --- | --- |
| `Asker` as `(string, CancellationToken) => Task<string>` | `(PromptQuestion, CancellationToken) => Task<PromptAnswer>`: show `question.Text` and its `Options`, and return `PromptAnswer.Choose(label)` or `PromptAnswer.Write(text)`. Own words are refused when there are options and `AllowsOther` is not set |
| `PromptTool.Handler` as `(JsonElement, CancellationToken) => Task<string>` | `(PromptToolCall, CancellationToken) => Task<PromptToolResult>`: the arguments are `call.Arguments`, and a string converts to a result. `PromptTool.Create<TInput, TOutput>` is unchanged |
| `IToolProcessStarter.Start(workspaceFolder, workingFolder, command)` | `Start(PromptToolCommand command)` with the three as `WorkspaceFolder`, `WorkingFolder` and `Command`. Set `LIVEAI_TEMP` for the command to where it finds `TempFolder`, and the `Variables` (`null` removes one) |

#### Events and results

| Before | Now |
| --- | --- |
| `PromptToolCallEvent.Arguments` | `Input`, which is a `JsonElement` now; `Input.GetRawText()` is the text it was |
| `PromptUsage.CostUsd` | gone, no cost is reported |
| `PromptContext.Limit` and `Used`, 0 when not known | `long?` and `double?`, `null` when not known |
| `PromptWindow.Length`, zero when not known | `TimeSpan?`, `null` when not known |
| `new PromptTestResult { IsAvailable = ..., Error = ... }` | `Failure` alone, from which both follow; `new()` is available |
| `new PromptFailureEvent { Message = ... }` | `Failure = new PromptFailure { Kind = ..., Message = ... }` |
| `new PromptHistoryEntry { ... }`, `new PromptSessionInfo { ... }` | `Point` and `LastUsed` are required as well |
| `(long position, int index) = point` | a third value, `Part` |
| `StoreExtensions.ReadAttachment(store, path)` | `store.ReadAttachment(path)` |

### Exceptions

`PromptException` replaces every exception type of the library, and the .NET ones below, of which **the compiler finds no `catch`**. Write `catch (PromptException e) when (e.Failure.Kind == PromptFailureKind.NotFound)`. Wrong arguments of the call itself are still an `ArgumentException`, a cancelled token of the caller an `OperationCanceledException`, and the files of `session.Workspace` throw what .NET's file functions do.

| Before | `e.Failure.Kind` |
| --- | --- |
| `PromptSessionException` | any: catch `PromptException` without a filter. To throw one: `new PromptException(new PromptFailure { Kind = PromptFailureKind.Unknown, Message = message })` |
| `PromptSessionNotFoundException` | `NotFound`; its `Id` is the one given to the call |
| `PromptSessionOutputException` | `InvalidOutput`; `Output` is on `PromptException` |
| `PromptSessionStateException` | `WrongState`; `session.State` has the state |
| `PromptToolStartException` | `ToolMissing` |
| `ObjectDisposedException` of a session and its settings | `Disposed` |
| `OperationCanceledException` of a request whose session was closed | `Disposed` |
| `DirectoryNotFoundException` | `WorkspaceMissing`; `NotFound` from `GrantReadAccess` |
| `NotSupportedException` | `Unsupported` |
| `ArgumentException` for what is in a setup or the environment | `Configuration`. `Test` gives it as a failed result |
| `InvalidOperationException` of `LocalImageSetup.ListModels` | `Connection`, or what the service answered |
| `IOException`, `UnauthorizedAccessException` of the data folder | `Unknown`, with the error as `InnerException` |

### What changes without an error

#### Requests and closing

- An interrupted `Request` throws (`Interrupted`), where it returned the text written until then, which is `Output` of the exception now.
- `DisposeAsync`, and so `await using`, stops a running prompt, as well as requests in forks and helpers, where it let the prompt end. Call `await session.Finish()` first to let it.
- A session is open once, in all processes that share a data folder: loading or moving one that is open fails (`WrongState`, `session_open`), so dispose it first. `Delete` closes one that the same prompter has open.
- `Send` during a direct request no longer throws: the input runs as the next work. With a token that is cancelled already it throws and sends nothing.
- A request in a fork (`PromptRequestMode.Fork`) works with the session storage and the temporary folder of the session, where it had empty ones of its own, so what it writes there stays.
- `Request`, `Compact` and `Rewind` return when the watchers were called with everything they caused. So waits for events after them can go, and a slow watcher delays them.
- An answer that does not follow its schema goes back to the AI for correction, at most twice, before the request fails. The wrong ones show as messages and count as usage.
- Work fails at once when the tool retries for a used up limit or a failed sign-in, and after 10 minutes of other retries.
- Prompts of local sessions on one server run one at a time. `PromptEnvironment.LocalPrompts` allows more.

#### Environment and setups

- A key that came from the environment is not stored with a new session but read from it at each load, which fails without one (`missing_environment`). Sessions of 2.x keep the key they were stored with.
- An open session keeps the environment it was created or loaded with, where a changed `ImageGeneration` or `ToolProcesses` reached it.
- `Resolve` without a model or effort takes `Balanced` and `High`.
- `ListModels` of a local setup fails (`Connection`) when the server does not answer, where the list was empty.
- Programs are looked up on `PATH` only, never in the current folder.
- A blank `ApiKey` in a setup is refused (`Configuration`). Leave it `null` for the sign-in or the key of the environment.

#### Files and commands

- `.liveai-cache` is an ordinary folder of the workspace now, so look for the name in paths, prompts and instructions. What the AI downloads goes to `.liveai-temp/downloads`.
- `.liveai-temp` is no longer in the workspace folder. Commands find it as `$LIVEAI_TEMP`, file tools and `session.Workspace` by its old name. Where commands run elsewhere and cannot see a folder of this machine, give `PromptSessionOptions.TempFolder` an empty one they can.
- `search_files` leaves out what `.gitignore` files do, unless the AI names an ignored folder or sets `include_ignored`.
- A command the AI left running (`server &`) ends with the session. One that has to outlive it needs `setsid`.
- A stream opened with `StoreOpenMode.Replace` changes the file when it is disposed, not while it is written.
- Deleting or moving a link does so with the link, not with what it leads to.

#### Tools, events and history

- Arguments that do not fit the schema of a tool never reach its handler; the AI is told. `Tools.Add` refuses a schema that cannot be checked (`ArgumentException`).
- `[Description]` on types, properties and parameters reaches the AI.
- A web search is the call `search_web` of the server `liveai` with every tool, where Claude Code's was `WebSearch` and Codex's `web_search`, without a server.
- The history leaves out notes of the application and what a tool writes in the name of the user, such as the summary of a compaction.

### Tests with the fakes

- `new FakePrompter { Environment = ... }` is `new FakePrompter(environment)`, and `FakePrompt.Capability` (2.2) is `FakePrompt.Model.Capability`.
- `FakePrompter` refuses what `Prompter` does: a `WorkspacePath` that does not exist, a `LocalSetup` without a model, and `Load` of a session that is still open.

### Own implementations of the interfaces

| Interface | New members, besides the changed ones above |
| --- | --- |
| `IPrompter` | `Accounts`, `Tools`, `Reconfigure`, `Ask`, `LoadOrCreate`, `Read`, `Prune`, `ListModels(PromptImageSetup)`, `GetStatus`, `GetWindows`, `DisposeAsync`; for 2.2 also `ListModels(PromptSetup)` and `Resolve` |
| `IPromptSession` | `Model`, `Unfinished`, `Apply`, `Watch`, `Events`, `Start`, `Continue`, `Stop`, `Finish`, `Switch` |
| `IPromptSessionConfiguration` | `Delegation`, `Helpers`, `IsTaskFollowUpAllowed`, `IsWorkspaceWriteAllowed`, `Labels`, `IdleRelease`, `StatusInterval`, `IsReceiptConfirmed` |
| `IPromptSessionTransientConfiguration` | `Search`, `ApplicationInstructions`, `IsDetailReported`, `TempFolder`, `SessionStorageFolder` |
