# Usage

Runnable examples of `IPrompter` and `IPromptSession` in different situations.

## A question about a folder

```csharp
IPrompter prompter = new Prompter();

IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = "/path/to/project" });   // or CodexSetup, CopilotSetup

Console.WriteLine(await session.Request("Summarize what is in this folder."));
```

The setup names the tool and carries only what that tool needs. The model is chosen for the session by the library from how capable and how hard-working it should be (see below), on the subscription already configured in `claude`. The AI can reach only the workspace (the folder given as `WorkspacePath`) and the session storage and temporary folder (see below); without one the library makes a workspace folder for the session in its data folder, which is kept until the session is deleted or moved elsewhere.

## A single question

```csharp
PromptResult result = await prompter.Ask(new ClaudeSetup(), "Write a title for a note about sourdough.");
Console.WriteLine(result.Failure?.Message ?? result.Text);

PromptResult<Review> review = await prompter.Ask<Review>(new ClaudeSetup(), "Review the attached text.", new PromptAskOptions
{
    Session = new PromptSessionOptions { Model = PromptCapability.Fast, Effort = PromptEffort.Low },
    Request = new PromptRequestOptions { Attachments = [await PromptAttachment.FromFile("/path/to/text.md")] }
});

if (review.End == PromptEnd.Answered)
{
    Console.WriteLine(review.Value!.Summary);
}
```

`Ask` makes a session for the one question and deletes it afterwards, however it ends, so it is never listed and no conversation stays with the tool. A failure of the work is in the result and not thrown, also an answer that does not fit the type (`InvalidOutput`); what `Create` refuses, a wrong argument and your own token throw. What the AI changes in a workspace you give stays.

## Reading the answer as it is written

```csharp
using IDisposable watch = session.Watch(Show);

Console.WriteLine(await session.Request("Review Program.cs and explain each step."));

void Show(PromptEvent happened)
{
    if (happened is PromptMessageEvent message)
    {
        Console.WriteLine($"[{message.Text}]");
    }
}
```

`Request` returns when the AI has finished. What the AI writes while it works arrives in the events, each message when it is written, including its progress notes, and the watchers have been called with all of it when `Request` returns. To show the text while it is still being written, take the deltas from the events:

```csharp
void Show(PromptEvent output)
{
    switch (output)
    {
        case PromptDeltaEvent delta:
            Console.Write(delta.Text);       // a piece of the message being written
            break;
        case PromptMessageEvent:
            Console.WriteLine();             // the whole message, which the deltas made up
            break;
    }
}
```

## GitHub Copilot

```csharp
IPromptSession session = await prompter.Create(new CopilotSetup { WorkspacePath = "/path/to/project" });
```

It runs on the sign in of the `copilot` command, or on a GitHub token given as `ApiKey`. Which models there are depends on the plan; a plan that only lets Copilot choose offers `auto` alone. A capability is matched among the Claude and GPT models where the account has any, and another vendor's model is named to be used. Copilot reports no usage for a model call that was interrupted.

## Choosing capability and effort, and letting the AI change files

```csharp
IPromptSession session = await prompter.Create(new CodexSetup { WorkspacePath = "/path/to/project" });
session.Configuration.Model = PromptCapability.Strong;
session.Configuration.Effort = PromptEffort.High;

await session.Request("Add a unit test for the parser and make it pass.");
```

What a session starts with can be given when it is made, as `PromptSessionOptions`: the model, the effort, the instructions, the switches, the storage, the helpers, and the tools, MCP servers, asker and search of the application. `Load` takes them too, for what is to be different or is not stored, and `Apply` gives them to an open session, all of them or, when one is not allowed, none. What is left out is not set: a new session then has its default (`Balanced`, `High`, no shell, no system access, no web, no image generation, no instructions), and a stored or open one keeps what it has.

```csharp
PromptSessionOptions options = new() { Model = PromptCapability.Strong, Effort = PromptEffort.High, IsShellAllowed = true };
IPromptSession prepared = await prompter.Create(new ClaudeSetup(), options);

prepared.Apply(new PromptSessionOptions { Effort = PromptEffort.Max, Instructions = "Be brief." });
```

`session.Configuration` and `session.Transient` are where the settings are read, and where a single one is changed or cleared.

The AI never asks for permission and may create, edit and delete in its workspace, its session storage and its temporary folder, so point it only at a folder it may change. A relative path the AI uses is relative to the workspace, like in a shell. Which model runs is the library's business, see "How a model is chosen".

## Naming the model

```csharp
IReadOnlyList<PromptModelChoice> models = (await prompter.ListModels(new ClaudeSetup())).Models;

session.Configuration.Model = PromptModelTarget.Named(models[0].Id);                  // "fable", "opus", ... for Claude Code; "sol", "terra", ... for Codex
session.Configuration.Effort = PromptEffortTarget.Named(models[0].Latest.Efforts[^1]); // the tool's own names, weakest first

session.Configuration.Model = PromptModelTarget.Named("opus", "5.6", PromptCapability.Max); // pinned to a version, with a fallback
session.Configuration.Model = PromptCapability.Strong;                                // back to a general choice
```

`ListModels` also says whether the tool listed them (`IsFromTool`) or the library fell back on the ones it knows.

`Model` and `Effort` each hold one choice, general or named, and are independent of each other. Without a version the session follows the tool to newer ones and says when it moved. What is named but no longer offered is replaced and said in a `PromptNoticeEvent` whose `IsModelChange` is set: a missing model by the one for the fallback capability (the one its name implies when none is given, else `Balanced`), and a level the model does not offer by the next one below it.

```csharp
PromptModelResolution found = await prompter.Resolve(new ClaudeSetup(), PromptCapability.Max, PromptEffort.High);
// found.ModelId and found.EffortLevel are what a session would run right now
```

## A session with an API key

```csharp
IPromptSession session = await prompter.Create(new ClaudeSetup { ApiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") });

Console.WriteLine(await session.Request("Say hello."));
```

A key in the setup is stored with the session, in plain text in its file in the data folder (readable by the current user only on Linux and macOS), so a session that is loaded later runs on the same key. To store none, and to give every new session of a tool the same key, set it once on the environment (`prompter.Reconfigure(prompter.Environment with { ClaudeApiKey = key })`, `CodexApiKey` for Codex, `CopilotApiKey` for a GitHub token): a setup without a key of its own uses it. The session stores only that it did, and `Load` reads the key from the environment again, so a new key reaches old sessions too, and fails when the environment has none any more.

Keys and addresses are not picked up from the application's environment variables (`ANTHROPIC_API_KEY`, `OPENAI_API_KEY`, `ANTHROPIC_BASE_URL` and the like never reach a tool): pass them as above, and a proxy or router as `BaseUrl` on a setup, or `ClaudeBaseUrl` and `CodexBaseUrl` on the environment.

## Resuming later

```csharp
string id = session.Id;

// ... later, possibly in another process (prompter.List() shows the identifiers that are stored)
IPromptSession resumed = await prompter.Load(id);

Console.WriteLine(await resumed.Request("What did I ask you before?"));
```

`Load` needs only the identifier: the stored link holds the setup the session was created with, so the tool is read from it, and where the tool is found comes from the environment of the prompter that loads it. The session comes back with its workspace and its whole configuration (model, effort, the switches and the instructions); the tools, MCP servers, asker, session storage and temporary folder belong to the session object, so give the first three again, in the options of `Load` for one. A session is open once: loading one that is open, here or in another process, fails as `WrongState`, while one this process is just closing is waited for. The prompter that loads must use the same data folder as the one that created the session, and a tool configured with another configuration folder than the one that made the session cannot find it.

`LoadOrCreate` is for an application that keeps one conversation per user or project and wants to go on with it, whatever became of it:

```csharp
string? id = File.Exists("session.txt") ? await File.ReadAllTextAsync("session.txt") : null;
PromptOpened opened = await prompter.LoadOrCreate(id, new ClaudeSetup { WorkspacePath = "/path/to/project" }, new PromptSessionOptions { IsWebAllowed = true });
await File.WriteAllTextAsync("session.txt", opened.Session.Id);

if (opened.IsNew)
{
    await opened.Session.Request("Read the project and remember its layout.");
}
```

It makes a new session when there is none with the identifier (or the identifier is `null`) or the tool no longer has its conversation. A stored one is taken to the workspace and the provider of the setup when they are others (`IsMoved`, `IsSwitched`), and the options go over what is stored. One that is open still fails as `WrongState`.

## Changing capability and effort mid-conversation

```csharp
session.Configuration.Model = PromptCapability.Max;
session.Configuration.Effort = PromptEffort.High;

await session.Request("Now make the change you proposed.");
```

Nothing happens when a setting is assigned: the session takes all of them together when the next prompt starts, so a process that is kept alive is restarted at most once however many of them are changed, and a prompt that is running keeps what it started with. A value that is not allowed throws where it is assigned and changes nothing. To change several together use `Apply`. `Switch` moves the session to another provider (see below).

## Structured output and input

```csharp
public enum Strictness { Lenient, Strict }
public sealed record ReviewRequest(string Task, string Text, Strictness Strictness);
public sealed record Review(string Summary, int Score, string[] Problems);

Review review = await session.Request<ReviewRequest, Review>(new ReviewRequest("Review the text for clarity and score it from 1 to 10.", "The cat sat on the mat.", Strictness.Strict));

Console.WriteLine($"{review.Score}: {review.Summary}");
```

An object as the input writes the prompt as JSON, and that is the whole prompt, so it carries its own instruction in `Task`. The AI is held to the schema of `Review`, and the answer arrives as a `Review`. With a text prompt, `session.Request<Review>("Review this: ...")` does the same, and a string with the data written into it puts an object after an instruction. Both fail as `InvalidOutput` (with the raw text in `Output`) if the AI does not produce a `Review`. An answer that does not follow the schema is sent back to the AI to be corrected, at most twice, before the request throws. An output type that is not an object works too (`bool allowed = await session.Request<bool>("Is this allowed? Answer true or false.");`): it is asked for in an object with one property, `value`, and unwrapped again.

What is allowed right now, such as the names of what there is, is given with the request and need not be in the type:

```csharp
public sealed record Ticket(string Title, string Assignee);

PromptRequestOptions options = new() { AllowedValues = new Dictionary<string, IReadOnlyList<string>> { ["assignee"] = ["ana", "ben"] } };
Ticket ticket = await session.Request<Ticket>("Write a ticket for the login problem.", options);
```

The key is the path of the property as the answer has it: names separated by dots, where a list stands for each of its entries (`steps.assignee`), and an empty text for an answer that is itself a text or a list of texts.

## Trimming and native AOT

```csharp
[JsonSerializable(typeof(ReviewRequest))]
[JsonSerializable(typeof(Review))]
internal sealed partial class AppJson : JsonSerializerContext;

Review review = await session.Request(new ReviewRequest("Review the text.", "The cat sat on the mat.", Strictness.Strict), AppJson.Default.ReviewRequest, AppJson.Default.Review);
```

The library runs in a trimmed application and with native AOT. What takes a type alone reads it by reflection there and is marked for the compiler to warn of; `Request`, `Send` and `PromptTool.Create` each take the `JsonTypeInfo` of the type instead. Schemas, inputs and answers are the same either way: of the generated code only the members of the types are used, not the options it was generated with. One thing differs: generated code does not run the initializer of an `init` property that the JSON leaves out, which then has the default of its type, so give such a value in the constructor.

## Working on files

```csharp
// The AI reads and edits only the workspace, the session storage and the temporary folder, only through the library's file tools, with no shell (see the shell example).
await using IPromptSession project = await prompter.Create(new ClaudeSetup { WorkspacePath = "/path/to/project" });
Console.WriteLine(project.WorkspacePath);

// IsSystemAccessAllowed = true lets the AI use any path on the machine.
await using IPromptSession open = await prompter.Create(new ClaudeSetup { WorkspacePath = "/path/to/project" });
open.Configuration.IsSystemAccessAllowed = true;
```

The workspace path is the folder the tool runs in, so Claude Code, Codex, Copilot and OpenCode find the instruction files of the project (`CLAUDE.md`, `AGENTS.md`) there, as they do when you start them in that folder, and the file tools take relative paths relative to it. It is stored with the session, so `Load` brings it back; `session.WorkspacePath` reads it and `Move` changes it. The AI cannot build, test or run commands; add a tool of your own for the commands you allow. A session without the shell and system access reads the project's instruction files but none of its tool settings (hooks, plugins, MCP servers), and cannot change anything inside `.git`.

## A workspace the AI only reads

```csharp
await using IPromptSession reader = await prompter.Create(new ClaudeSetup { WorkspacePath = "/path/to/project" }, new PromptSessionOptions { IsWorkspaceWriteAllowed = false });
await reader.Request("How does the parser handle comments?");
```

No tool of such a session can change a file outside `.liveai-session` and `.liveai-temp`, whatever path or link it uses and also with system access. Its helpers and branches have it too, and several such sessions can read one folder at the same time. A shell could write, so allowing both is refused (`Configuration`, code `shell_writes`). Your own tools and MCP servers are not affected. It is stored with the session; changed on an open one it counts from the next prompt, which then first stops the background tasks that may still write.

## A working directory that can reach the machine

```csharp
await using IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = "/path/to/project" });
session.Configuration.IsSystemAccessAllowed = true;
session.Configuration.IsShellAllowed = true;

await session.Request("Compare Program.cs with /etc/hosts and run the tests.");
```

With `IsSystemAccessAllowed = true` (a stored setting, false by default, that can be changed at any time) the folder is only where relative paths start, and the AI may also give absolute paths of the machine or paths that climb out of the folder, so use it only when the AI may read and write anything the program can. Without it every path, absolute or not, stays inside the folder. The workspace is also where the shell starts.

To show the AI one other folder without letting it change anything there, grant it for as long as it is needed, also while the AI works, and tell it where the folder is:

```csharp
using (session.GrantReadAccess("/home/me/other-copy"))
{
    await session.Request("Bring the changes described in /home/me/other-copy/CHANGES.md into this project.");
}
```

## Giving the AI data and collecting what it makes

```csharp
await using IPromptSession session = await prompter.Create(new ClaudeSetup());
await session.Workspace.WriteText($"{PromptStorageNames.Session}/todo.md", "- write the report");

await session.Request("Add three items to .liveai-session/todo.md and put a summary in .liveai-session/summary.md.");

Console.WriteLine(await session.Workspace.ReadText($"{PromptStorageNames.Session}/summary.md"));
```

`session.Workspace` is an `IStore` with the paths the AI's file tools use: the workspace for relative paths, and two storage folders next to it, named by `PromptStorageNames`. Both belong to the session object: they start empty, nothing in them is stored, and they are lost when the session is disposed. `.liveai-session` is kept in memory up to `Storage.MemoryLimit` (32 MiB by default) and the rest moves to files in the background, with `Storage.FileLimit` (256 MiB) as the largest single file and no limit on the total, so a large file does not fill memory. `.liveai-temp` is a real folder in the library's data folder, never in the workspace, which commands reach through the `LIVEAI_TEMP` environment variable; what was not used for `Storage.Retention` (30 minutes by default) is removed, and it is where what the AI downloads goes. They are where to put what the AI should read (a document from a database, a file too large for a prompt) and where to find what it makes (a summary, generated images) without touching the workspace. `session.Configuration.Storage` sets the three limits. A helper the AI starts with `delegate` and a request in a fork share both, and a branch gets its own.

Either place can be a folder of yours, given when the session is opened:

```csharp
await using IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = "/mnt/build-machine/project" }, new PromptSessionOptions
{
    TempFolder = "/mnt/build-machine/temp/session-42",
    SessionStorageFolder = "/var/cache/my-app/session-42"
});
```

Each has to exist, be apart from the workspace and be for this session alone: everything in the temporary folder is removed when the session is closed, and the files the library wrote to the other one. The folders themselves stay, so they can be mounts.

Since what is removed cannot be brought back, the temporary folder has to be empty when the session is opened (`lost+found` aside), so put files in it once it is open. The one exception is a folder that a session which did not close left files in, which a `.liveai-chosen` file of the library's there tells. Another open session cannot take the folder.

## Giving the AI tools

```csharp
public sealed record Lookup(string Name);
public sealed record Customer(string Name, string Plan, int Seats);

await using IPromptSession session = await prompter.Create(new ClaudeSetup());

session.Transient.Tools.Add(
    PromptTool.Create<Lookup, Customer>("find_customer", "Finds a customer by name and returns its plan and seats.", async (input, cancellation) => await customers.Find(input.Name, cancellation)));

Console.WriteLine(await session.Request("How many seats does Acme have?"));
```

The AI calls `find_customer` itself when it needs it, and the call runs in your process.

A tool can have no input, give images and text files with its result, and put out text while it runs:

```csharp
session.Transient.Tools.Add(PromptTool.Create<PromptToolResult>("take_screenshot", "Shows the running game.", async (call, cancellation) =>
{
    call.Output.Report("Waiting for the next frame\n");
    PromptAttachment picture = new() { Name = "game.png", MediaType = "image/png", Content = await game.Capture(cancellation) };
    return new PromptToolResult { Text = "The game as it is now.", Files = [picture] };
}) with { Context = mainThread });   // a SynchronizationContext: the handler runs on the main thread
```

The AI sees the picture in the tool's result. What is reported to `Output` is for the application (see Watching everything the AI does); the AI gets only the result. Without a `Context` a handler runs on the thread pool.

## Letting the AI ask the user

```csharp
await using IPromptSession session = await prompter.Create(new ClaudeSetup());
session.Transient.Asker = async (question, cancellation) =>
{
    Console.WriteLine($"The AI asks: {question.Text}");

    foreach (PromptQuestionOption option in question.Options)
    {
        Console.WriteLine($"- {option.Label}: {option.Description}");
    }

    string reply = await Task.Run(Console.ReadLine, cancellation) ?? string.Empty;
    return question.Options.Any(option => option.Label == reply) ? PromptAnswer.Choose(reply) : PromptAnswer.Write(reply);
};

Console.WriteLine(await session.Request("Rename the project folder to whatever I prefer."));
```

`Asker` is a `PromptAsker`, a function from a `PromptQuestion` to a `PromptAnswer`. While it is set the AI has an `ask_user` tool, and it calls it when it needs something only you can say; the answer you return is the tool's result. A question can have a `Header` and `Options` (each a label and a description), of which the user chooses exactly one, or any number with `AllowsMultiple`; with `AllowsOther`, which a question without options always has, they can answer in their own words. An answer that does not fit the question (a label that is not offered, two where one is asked for, own words where they are not allowed) reaches the AI as an error. Leave it null and the AI is never offered the tool, so it must decide on its own. The request waits for your reply.

## Letting the AI run commands

```csharp
await using IPromptSession session = await prompter.Create(new ClaudeSetup());
session.Configuration.IsShellAllowed = true;

Console.WriteLine(await session.Request("Run the unit tests in /path/to/project and tell me which ones fail."));
```

The `shell` tool runs any command on this machine with the rights of the user your program runs as, so enable it only for an AI and a task you trust that far; the confinement of the file tools does not limit it. It is off by default. Commands start in the workspace, unless the AI gives a working directory, and a command that runs longer than its timeout is stopped. What a command leaves running (`server &`) ends when the session closes. A command can signal any process the user may, but the AI's tools and commands run apart from your program (their own session, or their own console on Windows), so one that signals its process group or parent, such as `kill 0` in a script's cleanup, does not end your program.

## Running the commands of the AI somewhere else

```csharp
prompter.Reconfigure(prompter.Environment with
{
    ToolProcesses = new ContainerStarter(),
    FileToolCommand = "dotnet /opt/liveai/Markwardt.LiveAi.Files.dll"
});

sealed class ContainerStarter : IToolProcessStarter
{
    public System.Diagnostics.Process Start(PromptToolCommand command)
    {
        System.Diagnostics.ProcessStartInfo start = new("docker", ["exec", "-i", "-w", "/workspace", "my-container", "sh", "-c", command.Command])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        return System.Diagnostics.Process.Start(start)!;
    }

    public bool Confines(string workspaceFolder) => true;
}
```

`ToolProcesses` starts the AI's commands, for example in a container; `Confines` says that nothing the AI writes may be trusted here. A real starter also maps `command.WorkingFolder`, makes `command.TempFolder` available with its path in `LIVEAI_TEMP` (where the commands cannot see a folder of this machine, choose one with `TempFolder` of the options that shows a folder of theirs, such as a mount), and sets and removes what `command.Variables` says. The file tools still work on the workspace folder of the session, so that folder has to show the same files, for example as a mount.

`FileToolCommand` is optional and saves bringing files over such a mount only to look through them: finding, searching, listing everything, copying and deleting folders inside the workspace, and inside a temporary folder you chose, are then done there by the program of the package `Markwardt.LiveAi.Files`, with the same results. The end of a session waits up to five minutes for it to empty your temporary folder. Give it where your mount shows a link as what it leads to (such as `sshfs -o follow_symlinks`): without it, deleting a folder that holds such a link, also the emptying of your temporary folder when a session ends, deletes what the link leads to. Its README tells how to put it into an image; it needs .NET there, no network, and the version of the library. If it does not work, those tools fail and say why.

## Letting the AI look at images and read the web

```csharp
session.Configuration.IsWebAllowed = true;

await session.Request("Look at docs/design.png, then read https://example.com/spec and say what differs.");
```

Every session has a `view_image` tool for a PNG, JPEG, GIF or WebP file (up to 5 MB). It reaches what the file tools reach: the workspace, the session storage and the temporary folder, and any path of the machine when the session allows system access. It is offered while the selected model takes images and the engine can be shown images. `IsWebAllowed`, off by default, is described below.

## The web and the tools every session has

```csharp
session.Configuration.IsWebAllowed = true;

await session.Request("Find out what changed in the latest stable .NET release and compare notes.md with notes-old.md.");
```

`IsWebAllowed` gives the AI the web with no restriction, as this machine with its network access, so addresses on the local network and on this machine are reachable too, except for an AI kept to its workspace, one with neither the shell nor system access or whose workspace the starter of `ToolProcesses` confines (`Confines`): there `fetch_url` and `download_url` reach the public internet only, also after a redirect, and refuse this computer, private and reserved addresses and the networks the computer is attached to, and use no proxy. It has two parts, with no key and no other software. A `fetch_url` tool reads text from an http or https address (HTML reduced to readable text unless it asks for `raw`, binary content refused, cut at 40000 characters unless the AI asks for up to 200000; a refusal or a cut names `download_url`). A `download_url` tool saves a file of any kind from an address into a store without it passing through the conversation, by default in `.liveai-temp/downloads` under the name in the address with a number added before it would replace anything, and never replaces a file; a file larger than `Storage.FileLimit` is refused and nothing is kept. For searching, when the tool has a web search of its own (Claude Code and Codex do) the AI is simply allowed to use it; otherwise (Copilot and OpenCode) the AI is given a `search_web` tool that reads DuckDuckGo's plain HTML page. That page is not an API, so the tool is best effort: it can change or turn the library away. The library spaces its requests at least two seconds apart, and when DuckDuckGo turns a search away it pauses searching for a minute and tells the AI so. The web is off by default, and changing the switch ends a kept process of an engine that is told about it when it starts.

Every search is reported the same way, in events and in the history: a `search_web` call of the server `liveai` with the input `{"query": ...}`. Do not rely on its result: a vendor's search reports what it reports, and Codex gives back only the query. To search through a service of your own, on every provider and in place of their searches, implement `IPromptSearch`:

```csharp
session.Configuration.IsWebAllowed = true;
session.Transient.Search = new MySearch(apiKey);
```

`Search` returns a title, an address and a snippet for each result, and an exception from it reaches the AI as the error of the search. Like the asker it is not stored, so set it again after `Load`; a change applies from the next prompt, and helpers use it too. `IsWebAllowed` still decides whether the AI can search at all.

Four more tools are offered to every session, with no switch: `current_time` (the date and time in UTC and the local zone, or any zone the AI names, since a model cannot know it), `tool_search` (finds a tool by words and gives its description and input schema, over the library's own tools and yours, not those of external MCP servers), `diff_files` (a unified diff of two text files of the workspace, the session storage or the temporary folder) and `delegate`. `delegate` hands a self-contained task to a helper AI, by default of the same model, with the same tools, workspace, session storage, temporary folder and settings, and returns its answer, so that the details stay out of the AI's own conversation; with `share_context` the helper continues a fork of the conversation as it stood after the last finished request, and is told the request being worked on now (a tool's session id only becomes known when a request ends, so the fork cannot hold the request in flight), instead of knowing nothing. A helper cannot delegate in turn, at most three run at once, its usage is added to the session's, and it is removed when it is done. Their names are taken, so your own tools cannot use them.

Give the AI other kinds of helper by listing them; it picks one by name from the descriptions:

```csharp
session.Configuration.Helpers =
[
    new() { Name = "searcher", Description = "Finding things in files", Setup = new CodexSetup(), Model = PromptCapability.Fast, Effort = PromptEffort.Low },
    new() { Name = "reviewer", Description = "Checking finished work", Setup = new ClaudeSetup(), Model = PromptModelTarget.Named("opus") }
];
session.Configuration.Delegation = PromptDelegation.ChoicesOnly;
```

The list is the only limit (a choice may be stronger than the session's model), so show it to the user and leave out what is switched off. `Delegation` is `Open` by default, where the AI may also name none and get its own provider and model; with `ChoicesOnly` and an empty list, or with `Off`, there is no `delegate`. Both are stored with the session, API keys of the setups included, and apply from the next prompt. A setup's workspace path is ignored, and a key it lacks is taken from the environment and not stored. A helper of another provider **sends the task, and whatever it reads of the project, to that provider's company**; with `share_context` it is handed the history of the session, within the same budget as a move.

Both `shell` and `delegate` take `background`: the call then returns a task identifier at once and the command or helper keeps running, so the AI can do other things and write status updates meanwhile. Three tools follow such tasks and are offered whenever the shell or the delegation is: `task_wait` (waits until a task ends or a timeout, default 60 seconds, passes, and reports ended tasks with their results and running ones with their latest output), `task_output` and `task_stop`. Tasks are stopped when the session ends or its work is interrupted, and at most 16 run at once.

Each end of a task is a `PromptTaskEvent` (identifier, what it ran, how it ended). The AI is told to wait for its tasks before it replies, but if it does not, and `session.Configuration.IsTaskFollowUpAllowed` is on, the result of a task that ends unseen starts a turn of its own, which uses tokens without a prompt (it is off by default). After an interrupt or a load, the AI is told which tasks it lost.

## Making images

```csharp
prompter.Reconfigure(prompter.Environment with { ImageGeneration = new OpenAiImageSetup { ApiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY") } });
// or a Stable Diffusion server on this machine (AUTOMATIC1111 or Forge, started with its API on):
// prompter.Reconfigure(prompter.Environment with { ImageGeneration = new LocalImageSetup { Server = new Uri("http://localhost:7860"), Models = new PromptImageModels { Fast = "turbo.safetensors", Strong = "refined.safetensors" } } });

IPromptSession session = await prompter.Create(new ClaudeSetup());
session.Configuration.IsImageGenerationAllowed = true;
await session.Request("Make three draft icons of a lighthouse, 256x256, save them as art/icons/lighthouse, then tell me which one is best after you look at them.");
```

While the session allows it and the environment has an `ImageGeneration` setup, the AI has a `generate_image` tool. It gives a description and a path, and optionally a size, a quality (`draft`, `standard` or `high`) and a count of 1 to 4; the image is saved as a file where the AI says, with the extension of what was made, numbered when there are several, and a file that is there is never replaced. What else the AI can ask for depends on the service: OpenAI can make a transparent background (not with `gpt-image-2`, which the API refuses it for, so the tool does not offer it there); Stable Diffusion takes a negative prompt and a seed and reports the seed it used. The tool does not show the AI the image: the AI can look at it with `view_image`.

The AI chooses how capable the image model is, for each task, with the `capability` argument of `generate_image`: `fast`, the everyday one, final images included, or `strong`, for fine detail such as dense text and for precise edits. With OpenAI they are the newest Flare and Sunburst models the key can use (`gpt-image-2.6-flare` and `gpt-image-2.6-sunburst` when the service cannot be asked), unless you name your own, one or both:

```csharp
prompter.Reconfigure(prompter.Environment with { ImageGeneration = new OpenAiImageSetup { ApiKey = apiKey, Models = new PromptImageModels { Strong = "gpt-image-2.6-sunburst" }, BaseUrl = new Uri("https://proxy.example/v1") } });
```

A named model is used as it is, and what the service says when it refuses it is what you get. With Stable Diffusion they are the checkpoints of `Models`, which needs both. With one model for both (`PromptImageModels.All(...)`) the AI is not offered the choice. Only the switches are stored with the session; the service and its key come from the environment of the prompter when the session is created or loaded, or from `session.Transient.ImageGeneration`, which takes its place for that session, its helpers and its branches, and like `Search` is given again at each load.

An image costs money or a graphics card for a while. The key is given by your code (read it from where you keep secrets), lives in the environment and is not stored with sessions, and is never logged. The setup only says how to reach the service. What to draw, the size, the quality, the count, a negative prompt and a seed are for the AI to ask for through the tool, and the generator can also be used without a session. For Stable Diffusion the quality becomes a number of steps the library chooses (8, 20 and 35), so a turbo model that wants fewer is not tuned for. A checkpoint is named by the title the server lists, the `Id` of a model that `prompter.ListModels(new LocalImageSetup { Server = server })` returns (it fails as `Connection` when the server does not answer). For an `OpenAiImageSetup` it returns the image models the key can use. Each `PromptImageModel` says what it can do (`Features`) and, for OpenAI, for which capabilities it is used when you name none (`Automatic`).

An application can make images itself with the same generators, and give the AI one of its own (`new CustomImageSetup { Generator = ... }`, an `IPromptImageGenerator` whose `Features` decide what the tool offers):

```csharp
IPromptImageGenerator generator = new IPromptImageGenerator.Factory().Create(new OpenAiImageSetup { ApiKey = apiKey });
IReadOnlyList<PromptImageResult> images = await generator.Generate(new PromptImageRequest { Prompt = "A lighthouse at night", Quality = PromptImageQuality.Draft });
await File.WriteAllBytesAsync("lighthouse.png", images[0].Content);
```

### Editing images

```csharp
session.Configuration.IsImageGenerationAllowed = true;
session.Configuration.IsImageEditingAllowed = true;
await session.Request("Put a red hat on the fox in this picture.", new PromptRequestOptions { Attachments = [await PromptAttachment.FromFile("fox.png")] });
```

Editing is off by default, since it sends files to the image service. While it is on, `generate_image` also takes `images`, existing PNG, JPEG or WebP files (up to 5 MB each) that the AI's file tools can read, and where the service can, a `mask` and a `strength`. The result is always a new file, and the original stays.

- **OpenAI** follows an instruction, takes up to 16 images (the one to edit first, then others to take things from) and treats a mask, a PNG whose transparent areas mark what to change, as guidance.
- **Stable Diffusion** takes one image and repaints it from a description of the result, not an instruction. In a mask white areas are repainted, and `strength` (0.75 when left out) says how far it may move from the original.

Images you attach to a prompt or send into running work are also saved in the session storage, under `.liveai-session/attachments/`, and the AI is told where, so it can edit what you gave it. The session storage is lost with the session, so after a load an image has to be attached again to be edited.

A generator of your own is offered images only when its `Features` say `Editing`. One that wraps the library's has to pass on `Images`, `Mask`, `Strength`, `Features` and `PromptGuide`.

## Sending images and files with a prompt

```csharp
PromptAttachment screenshot = await PromptAttachment.FromFile("/path/to/screenshot.png");
PromptAttachment notes = await PromptAttachment.FromFile("/path/to/notes.md");

Console.WriteLine(await session.Request("What is wrong in this screenshot? The notes say what it should look like.", new PromptRequestOptions { Attachments = [screenshot, notes] }));

PromptAttachment fromMount = await project.Workspace.ReadAttachment("docs/diagram.png");   // from any IStore
Review review = await session.Request<Review>("Review this diagram.", new PromptRequestOptions { Attachments = [fromMount] });
```

The image is shown to the AI, the markdown file is put into the prompt as text, and a PDF would be shown to Claude Code (the others refuse it as `Unsupported`, as any type a tool cannot take). Files that the AI should read in parts are better put in the session storage or the workspace than attached.

## Disposing a session

```csharp
await using IPromptSession session = await prompter.Create(new ClaudeSetup());

await session.Request("Read the project and remember its layout.");
await session.Request("Which folder holds the tests?");
```

A session keeps the tool's process alive between prompts, so the second prompt reuses the process of the first, which saves a start per prompt. The capability and effort can be changed between prompts without ending it (OpenCode starts a new process for a changed model or context size). Disposing the session stops what runs, ends the process and stores the configuration if it changed: `DisposeAsync` (or `await using`) returns when that is done, and `Dispose` does not wait for it. `await session.Finish()` lets the work that runs and the input that waits end first. `await prompter.DisposeAsync()` closes every session the prompter has open. If your program crashes or is killed, the tool's processes end too (on Linux and macOS this needs Perl); commands the AI started with `shell` may go on.

An application that keeps many sessions open can let the idle ones give their process back:

```csharp
IPromptSession session = await prompter.Create(new ClaudeSetup(), new PromptSessionOptions { IdleRelease = TimeSpan.FromMinutes(10) });
```

After that time without work or background tasks the process ends, and the next prompt starts it again with the same conversation, tools and watchers, which costs the start of the tool. It is off by default, and `Timeout.InfiniteTimeSpan` in options turns it off again.

## Watching everything the AI does

```csharp
using IDisposable watch = session.Watch(Report);

await session.Request("Fix the failing test in project/.");

void Report(PromptEvent output)
{
    switch (output)
    {
        case PromptMessageEvent message:
            Console.WriteLine(message.Text);
            break;
        case PromptToolCallEvent call:
            Console.WriteLine($"-> {call.Name} {call.Input}");
            break;
        case PromptToolResultEvent result:
            Console.WriteLine($"<- {(result.IsError ? "failed" : "ok")}");
            break;
        case PromptToolOutputEvent written:
            Console.Write(written.Text);
            break;
        case PromptUsageEvent usage:
            Console.WriteLine($"{usage.Usage.OutputTokens} tokens written");
            break;
    }
}
```

`Request` returns the answer text only. Everything else the AI does while it works is in the events as it happens, for a request in the main conversation (the default mode; a fork's events stay in the fork). A watcher is called with one event after the other, on another thread, and may call the session.

To read them in a loop instead, at your own pace:

```csharp
IAsyncEnumerable<PromptEvent> events = session.Events();   // everything from here on, until the session is closed
await session.Send("Fix the failing test in project/.");

await foreach (PromptEvent happened in events)
{
    if (happened is PromptStateEvent { State: PromptSessionState.Waiting })
    {
        break;
    }

    Console.WriteLine($"{happened.Work}: {happened}");   // Work is the same for all events of one prompt
}
```

`session.Usage` adds up the tokens; no cost in money is reported. It includes what helpers used, which `PromptUsageEvent`s and `PromptResult.Usage` do not. To count that against the helper's provider and account, read `PromptHelperEvent`, which also carries the usage windows and failures of helpers. Its `CallId` is the `delegate` call that started the helper and its `TaskId` the background task it is, if any; `PromptTaskEvent.CallId` ties a task to its call in the same way, and `PromptToolCallEvent.IsAnswer` marks the calls with which the AI answers a mixed request:

```csharp
session.Watch(happened =>
{
    if (happened is PromptHelperEvent { Happened: PromptUsageEvent used } helper)
    {
        Console.WriteLine($"{helper.Helper} ({helper.Provider}): {used.Usage.OutputTokens} tokens written");   // Helper is the name you configured, or null for the session's own model
    }
});
```

An application that shows only the messages turns the rest off, which also saves work where the tool can leave it out:

```csharp
session.Transient.IsDetailReported = false;   // from the next prompt on: no deltas, reasoning, tool calls or live output
```

Messages, results, failures, usage and limits are reported as before, and the history keeps the tool calls.

`PromptToolOutputEvent` is what a shell command, a background task or a tool of yours puts out while it runs, at most ten times a second for each and with the middle left out when it is much. `CallId` names the call and `TaskId` the background task. The whole result still comes with the `PromptToolResultEvent`.

## Setting up a session before a prompt

```csharp
session.Configuration.Model = PromptCapability.Fast;
session.Configuration.Effort = PromptEffort.Low;
session.Transient.Tools.Add(PromptTool.Create<Lookup, Customer>("find_customer", "Finds a customer.", (input, cancellation) => customers.Find(input.Name, cancellation)));

string answer = await session.Request("Summarize project/README.md in one line.");
```

`Labels` are for your own use: they are stored with the session and listed, so a session can be found by them.

```csharp
session.Configuration.Labels = new Dictionary<string, string> { ["user"] = "7" };

PromptSessionInfo? latest = (await prompter.List()).FirstOrDefault(info => info.Labels.GetValueOrDefault("user") == "7");
```

`prompter.Read(id)` gives everything that is stored of a session (`Info`, `Setup` and `Options`) without opening it, also of one that is open.

The configuration and the tools belong to the session and apply from the next prompt on; a request has only its mode, its schema and allowed values and, like `Send`, files, notes and a model and effort for that prompt.

## Reading the subscription status

```csharp
string model = (await prompter.Resolve(new ClaudeSetup())).ModelId;

foreach (PromptWindow window in await prompter.GetWindows(new ClaudeSetup()))   // the same shape for Codex and Copilot
{
    // Claude Code: "Session", "Week", "Week (Opus)"; Codex: "5 hours", "Week", whatever the plan has.
    Console.WriteLine($"{window.Name}: {window.Used:P0} of {window.Length?.TotalHours} hours, resets {window.ResetsAt}, pace {window.Pace:0.0}, {(window.Covers(model) ? "counts" : "does not count")} for {model}");
}
```

`Pace` is how fast a window was being used when it was read: 1 uses all of it exactly when it resets, 2 would use it up halfway, and it is `null` when the reset time or the length is not known or the window had only just started. `Covers` tells whether the use of a model counts towards the window. Reading sends no prompt. Windows need a subscription login: there are none on an API key or for local models, and a tool that reports none, such as one that is signed out, fails with a `PromptException`. `Test` reports them too (`PromptTestResult.Windows`).

## Signing in to accounts

```csharp
ClaudeSetup work = new() { Account = "/var/lib/my-app/accounts/work" };   // or CodexSetup, CopilotSetup

await using (IPromptSignIn signIn = await prompter.Accounts.SignIn(work))
{
    Console.WriteLine($"Open {signIn.Address} before {signIn.ExpiresAt:t}.");

    if (signIn.Code is { } code)
    {
        Console.WriteLine($"Enter {code} there.");          // Codex and Copilot
    }

    if (signIn.NeedsCode)
    {
        await signIn.Enter(Console.ReadLine()!);            // Claude Code: the page gives a code to bring back
    }

    PromptAccount account = await signIn.Completion;
    Console.WriteLine($"Signed in as {account.Name} ({account.Plan}).");
}

IPromptSession session = await prompter.Create(work with { WorkspacePath = "/path/to/project" });
```

An account is a folder with a sign-in and its sessions, so any number of them can be used side by side. `Get` says who it is, `SignOut` keeps the folder and `Forget` deletes it with its conversations. `Forget` only deletes a folder that `SignIn` made; `Adopt` takes over one that was signed in to some other way. Neither takes a folder that is or holds your home folder or the machine's sign-in. A setup without an `Account` is for the machine's own sign-in, which `SignIn` and `SignOut` only change with `allowMachine: true`.

## Giving the AI services linked to the account

```csharp
foreach (PromptConnector connector in await prompter.Accounts.ListConnectors(new ClaudeSetup()))
{
    Console.WriteLine($"{connector.Name}: {(connector.IsUsable ? "ready" : "has to be connected again")}");
}

IPromptSession session = await prompter.Create(new ClaudeSetup { Connectors = ["Google Calendar"] });   // CodexSetup has them too
```

A session gets none unless its setup names them, and then only those. All their tools run without asking, also those that change something.

## Letting the user choose the provider

```csharp
PromptProviderChoice choice = new()
{
    Provider = PromptProvider.Codex,
    Codex = new PromptProviderFields { Model = PromptCapability.Strong },
    Local = new PromptProviderFields { Address = new Uri("http://localhost:11434/v1"), Model = PromptModelTarget.Named("gemma4:26b") }
};

string stored = JsonSerializer.Serialize(choice);   // with the API keys in it, so store it like a key
IPromptSession session = await prompter.Create(choice.ToSetup("/path/to/project"), choice.ToOptions());
```

A `PromptProviderChoice` is what a settings page of an application needs: the provider, and for each provider the account, key, address, model and effort, which are kept while another is chosen. Printed it hides the keys.

## Finding, installing and checking a tool

```csharp
string path = prompter.Tools.Find(PromptProvider.Claude) ?? await prompter.Tools.Install(PromptProvider.Claude);   // runs the maker's installer
prompter.Reconfigure(prompter.Environment with { ClaudeCommand = path });

PromptToolStatus status = await prompter.GetStatus(new ClaudeSetup());
Console.WriteLine($"{status.Path} {status.Version}, signed in: {status.IsSignedIn}, {status.Failure?.Message}");
```

`GetStatus` sends no prompt, so it says that there is a sign-in or a key and not that it works.

## Checking that a tool works

```csharp
PromptTestResult result = await prompter.Test(new CodexSetup { ApiKey = Environment.GetEnvironmentVariable("CODEX_API_KEY") });
Console.WriteLine(result.Failure?.Kind switch
{
    null => "Codex works.",
    PromptFailureKind.ToolMissing => "Install Codex.",
    PromptFailureKind.Authentication => "Sign in to Codex.",
    _ => $"Codex is not available: {result.Error}"
});
```

The tool is run with a tiny prompt, so a missing command, a missing login and a wrong key all show up as a reason instead of as a failure in the middle of real work. The test ends as soon as the tool has answered and has no time limit of its own, so a model that is slow to load or to think is waited for; pass a `CancellationToken` to give up sooner.

## Trying two approaches from one point

```csharp
await session.Request("Read the project and propose how to add caching.");

await using IPromptSession alternative = await session.Fork();

await session.Request("Implement it with an in-memory dictionary.");
await alternative.Request("Implement it with a file cache.");
```

With `SkipRunning` it does the same while a prompt is running, without waiting for it and without what it has done so far:

```csharp
Task<string> work = session.Request("Refactor the parser.");
await using IPromptSession side = await session.Fork(new PromptForkOptions { SkipRunning = true });   // knows everything before the refactoring was asked for
```

The branch starts with everything the session has said and done and then goes its own way; each is resumable with its own `Id`. It has the same configuration, tools and workspace, and an empty session storage and temporary folder of its own, so give the branch a folder of its own (`WorkspacePath` of the options) if both write to it.

## Going back to an earlier point

```csharp
List<PromptHistoryEntry> history = await session.GetHistory().Take(50).ToListAsync();
PromptHistoryEntry proposal = history.First(entry => entry.Event is PromptMessageEvent && entry.Text.Contains("caching"));

await using IPromptSession branch = await session.Fork(new PromptForkOptions { At = proposal.Point });   // a new session that holds the conversation up to that point
await session.Rewind(proposal.Point);   // or take this session itself back there
```

The point of an entry is a place in the conversation: the conversation is kept up to the end of the exchange it belongs to, and everything after is no longer part of the one that was branched or rewound. A rewound session keeps its `Id`; the original conversation stays in the tool's own storage.

## Moving a session to another folder

```csharp
await using IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = "/path/to/project" });

await session.Move("/path/to/other-project");   // the same conversation, now working in another folder
await session.Move(null);                       // back to a folder the library makes for the session in its data folder (empty)
```

The conversation goes along: Claude Code finds a conversation by the folder it ran in, so the library copies it to the new folder, and the other tools need nothing. The session keeps its `Id` and settings, ends a kept process, and leaves the old folder alone. The folder becomes the `WorkspacePath` of the session (with the system access switch it had) and comes back with every `Load`. It fails as `WorkspaceMissing` for a folder that does not exist.

## Moving a session to another provider

```csharp
try
{
    await session.Request("Finish the refactoring.");
}
catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.UsageLimit)
{
    await session.Switch(new CodexSetup());   // the same session, now on Codex
    await session.Request("Finish the refactoring.");
}
```

The session keeps its `Id`, workspace, tools and settings, and the new provider is handed the history within a budget, with the whole of it in `.liveai-session/history.md`. Going back to a provider resumes its conversation with what happened since. A model or effort asked for by name becomes the general choice. The session has to be waiting, with no background task running.

## Telling the AI something with an input

```csharp
await session.Send("What is left to do?", new PromptSendOptions { Notes = ["The build now passes; the failing test you saw was fixed by hand."] });
```

The note comes with the input as a message from the application, not as something the user said, and stays in the conversation. It costs no answer of its own. `Request` takes the same `Notes` (and `Attachments`) in its `PromptRequestOptions`, which derive from `PromptSendOptions`, the options `Send` takes.

## Keeping the context from overflowing

```csharp
PromptContext context = await session.GetContext();
Console.WriteLine($"{context.Tokens} of {context.Limit} tokens ({context.Used:P0})");

if (context.Used > 0.75)
{
    await session.Compact();
}
```

`GetContext` counts what the conversation takes of the model's window, the tool's own instructions included (`Limit` and `Used` are `null` when the size of the window is not known), and `Compact` makes the tool summarize it. Both wait for the prompt that is running.

## Showing the conversation so far

```csharp
await foreach (PromptHistoryEntry entry in session.GetHistory().Take(20))
{
    Console.WriteLine($"{entry.Event.GetType().Name}: {entry.Text}");
}
```

The history is what the tool stored, newest first and read lazily (so `Take(20)` reads only the end of the file), with the AI's tool calls and their results. It works on a session loaded in another process too.

## Custom instructions

```csharp
session.Configuration.Instructions = "Answer in French. Never edit files outside project/src.";
```

The instructions are passed to the tool as a system prompt. They are stored with the session, so a `Load` brings them back, and they can be changed between prompts; the next prompt follows the new ones: Codex, which keeps the instructions a conversation started with, is given the new ones in a note (a developer message) with the prompt, and the others take them as their system prompt. Clearing them tells the AI that the earlier ones no longer apply.

What the application itself has to tell the AI goes beside them, so that an application that shows the user's instructions for editing does not show its own:

```csharp
session.Transient.ApplicationInstructions = "You are part of a bookkeeping program. Amounts are in euros.";
```

They come before the user's and are not stored, so give them at every `Load` (as `PromptSessionOptions.ApplicationInstructions`).

## Using an MCP server that exists already

```csharp
session.Transient.McpServers["issues"] = PromptMcpServer.Http("https://issues.example.com/mcp", bearerTokenVariable: "ISSUES_TOKEN");
session.Transient.McpServers["git"] = PromptMcpServer.Stdio("uvx", "mcp-server-git", "--repository", "/path/to/project");

Console.WriteLine(await session.Request("List the open issues that mention the parser, and the commits that touched it."));
```

The tools of both servers are offered next to the library's own, and all of them are allowed, so add only servers you trust. The token is read from the `ISSUES_TOKEN` environment variable and is never stored.

A server that wants other headers is given them, and an event tells whether each server could be connected:

```csharp
string ticketsKey = await File.ReadAllTextAsync("/run/secrets/tickets");
session.Transient.McpServers["tickets"] = PromptMcpServer.Http("https://tickets.example.com/mcp") with { Headers = new Dictionary<string, string> { ["X-Api-Key"] = ticketsKey } };

using IDisposable servers = session.Watch(happened =>
{
    if (happened is PromptServerEvent { State: PromptServerState.Failed } server)
    {
        Console.WriteLine($"{server.Name} is not available: {server.Error}");
    }
});
```

The values of headers are on no command line and in no file others can read. One that looks like a variable of the tool (`$NAME`, `${NAME}`, `{env:NAME}`) is refused, since a tool would replace it.

## Giving input at any time and watching the output

```csharp
using IDisposable watch = session.Watch(happened =>
{
    if (happened is PromptStateEvent change)
    {
        Console.WriteLine(change.State == PromptSessionState.Waiting ? "idle" : "at work");
    }
});

await session.Send("Look at project/src and tell me what is slow.");
await session.Send("Mind that Parser.cs is generated.");   // while it works: given to the AI at once and taken into the work
```

`Send` returns once the input was written to the running AI or queued for it (not when the AI has acted on it). Input sent while the session is `Responding` to a direct request waits for it and runs as the next work. Work that fails shows up as a `PromptFailureEvent` and the session goes on.

A failure says what kind it is:

```csharp
try
{
    await session.Request("Review project/src/Parser.cs.");
}
catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.UsageLimit)
{
    Console.WriteLine($"Out of allowance until {exception.Failure.ResetsAt}.");
}
```

An application that runs work on its own can hold it back for as long as waiting helps:

```csharp
PromptPause pause = new();
await pause.Wait();

try
{
    await session.Request("Review project/src/Parser.cs.");
    pause.Succeeded();
}
catch (PromptException exception) when (pause.Failed(exception.Failure))
{
    Console.WriteLine($"Going on at {pause.Until}.");
}
```

## Following one piece of work

```csharp
IPromptWork work = session.Start("Review project/src and list what is unclear.");

await foreach (PromptEvent happened in work.Events())
{
    if (happened is PromptToolCallEvent call)
    {
        Console.WriteLine($"-> {call.Name}");
    }
}

PromptResult result = await work.Result;
Console.WriteLine(result.End switch
{
    PromptEnd.Answered => result.Text,
    PromptEnd.Empty => "The AI had nothing to say.",
    PromptEnd.Interrupted => $"Interrupted after: {result.Text}",
    _ => result.Failure!.Message
});
Console.WriteLine($"{result.Usage.OutputTokens} tokens written");
```

`Start` returns at once with a handle that has the events of this work alone, its end and its usage. `Result` never throws, and `LastMessage` is the last thing the AI said where `Text` is all of it. `Request` is the short form: it waits and gives the text, or throws.

## Going on after a restart

```csharp
await using IPromptSession resumed = await prompter.Load(session.Id);

if (resumed.Unfinished is { } cut)
{
    Console.WriteLine($"Cut off at {cut.Started}: {cut.Input}");
    PromptResult result = await resumed.Continue().Result;
}
```

When the application ended, or closed the session, while the AI worked, the loaded session says what it was working on. `Continue` gives the AI the same input again, with a note that it was cut off and has to look first at what is done already. Any other prompt leaves it behind. Files, notes and a schema of the work are not stored, so give `Continue` those it still needs.

## Asking while the AI is busy

```csharp
Review direct = await session.Request<Review>("Review project/src/Parser.cs.");   // needs State == Waiting

Review mixed = await session.Request<Review>("How far along are you, in a Review?", new PromptRequestOptions { Mode = PromptRequestMode.Mixed });
Review side = await session.Request<Review>("Review project/src/Lexer.cs.", new PromptRequestOptions { Mode = PromptRequestMode.Fork });
Review next = await session.Request<Review>("Review project/src/Writer.cs.", new PromptRequestOptions { Mode = PromptRequestMode.Queued });
```

A direct request asks in the main conversation and throws if the AI is not idle. A queued one waits for the work that runs and for what came before it, and then runs as a direct one. A mixed request is given to the AI with the work it is doing and answered through a `respond` tool, so it can ask about work in progress. A fork request is asked in a throwaway copy of the conversation, so it never disturbs the main one (but it cannot see what the AI is in the middle of). It works with the session's `.liveai-session` and `.liveai-temp`, so what it writes there stays.

## Another model for one prompt

```csharp
await session.Request("Plan the change to the parser.", new PromptRequestOptions { Model = PromptCapability.Max, Effort = PromptEffort.High });
await session.Request("Make the change.");   // the model of the configuration again
```

`Model` and `Effort` hold for that prompt alone. A mixed request, and input sent while the AI works, join work that has its model already, so giving one there is refused.

## Correcting the AI while it works

```csharp
Task<string> task = session.Request("Refactor project/ to use the new logger.");
await Task.Delay(TimeSpan.FromSeconds(20));
await session.Interrupt();

try
{
    await task;
}
catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.Interrupted)
{
    Console.WriteLine($"Written until then: {exception.Output}");
}

string reply = await session.Request("Stop. Only change project/src/Parser.cs.");
```

`Interrupt()` stops the running prompt (its request throws as `Interrupted`, with what the AI had written as `Output`, and the event stream has a `PromptInterruptedEvent`), and the next request runs in the same conversation once the session is waiting again. Running tool calls are cancelled (the handler of a tool of yours should honor its token), and input sent with `Send` that the AI had not taken yet runs next. A tool that has not stopped after 10 seconds has its process ended, and the next request continues in a new one (the cut off turn may be missing from the history). To change course without stopping the AI, give it more input with `Send`, which it takes into the work it is doing.

## Status updates and confirming the request

```csharp
session.Configuration.IsReceiptConfirmed = true;
session.Configuration.StatusInterval = TimeSpan.FromMinutes(5);
```

The AI first says in a sentence or two what it understood, and reports about every five minutes what it has done and what comes next. Both are off by default and best effort: the AI is asked to, and nothing guarantees it. The messages arrive as ordinary `PromptMessageEvent`s, so nothing new is needed to show them. A model that thinks before it writes still thinks before it confirms, and a long tool call or long thinking delays an update. Helpers and one-off requests in a fork do neither.

## Stopping everything

```csharp
await session.Stop(TimeSpan.FromSeconds(3));
```

`Interrupt` ends the prompt that runs, and what waits goes on. `Stop` also drops the input and requests that wait, ends requests in forks, background tasks and commands, catches work that is just starting, and returns when the session is idle. A tool that does not stop by itself in the time given (10 seconds without one) has its process ended. The session can be used again right after.

## Deleting sessions

```csharp
await prompter.Delete(session.Id);   // closes it when this prompter has it open, then removes the stored link, the tool's conversation and the folder the library made for it
```

`prompter.List()` shows what is stored, so the identifiers need not be kept. `Prune` deletes what was neither loaded nor given a prompt for a time, never a session that is open, and returns what it deleted:

```csharp
await prompter.Prune(TimeSpan.FromDays(30), info => !info.Labels.ContainsKey("keep"));
```

## Reading a long conversation in pages

```csharp
List<PromptHistoryEntry> page = await session.GetHistory().Take(50).ToListAsync();
List<PromptHistoryEntry> older = await session.GetHistory(page[^1].Point).Take(50).ToListAsync();

// later: what has happened since the newest entry that was shown
List<PromptHistoryEntry> news = await session.GetHistory().NewerThan(page[0].Point).ToListAsync();
```

## Testing code that uses the library

```csharp
using Markwardt.LiveAi.Testing;

[Fact]
public async Task Reviews_CodeWithTheAi()
{
    FakePrompter prompter = new() { OnCreate = session => session.Reply(new Review("Looks fine.", 9, [])) };

    Review review = await new Reviewer(prompter).Review("var x = 1;");

    Assert.Equal(9, review.Score);
    Assert.Contains("var x = 1;", prompter.Sessions.Single().Prompts.Single().Text);
}
```

A tool is tested by calling it as the AI would:

```csharp
using Markwardt.LiveAi.Testing;

FakePromptSession fake = new();
fake.Transient.Tools.Add(PromptTool.Create<Lookup, string>("find_customer", "Finds a customer.", (input, _) => Task.FromResult($"{input.Name}: 5 seats")));

PromptToolResult result = await fake.CallTool("find_customer", """{"name":"Acme"}""");
```

Pass a `TimeProvider` (`new FakePrompter { Time = clock }`) to run the clock of the sessions on a time the test advances. The fake session answers from a script and records the prompts, and the requests it gives out are the real ones, so options and structured answers behave as in production. `FailServer("issues", "401")` makes an MCP server of the application's one that cannot be connected to. A prompt that has no scripted answer fails and shows the prompt. `Created` and `Tests` record the setups the code under test passed.

`session.Start<T>` is `Start` with an answer of a type, whose `Result` has the `Value`; `PromptAskOptions.Watcher` is told the events of a question; and `session.Delivered()` waits until the watchers have been given everything, also after the session was closed.

A question of `Ask` is scripted in `OnCreate` too, which is called for each one, and `prompter.Asked` has the session of each, with its `Setup`, `Configuration` and `Prompts`.

## Logging what sessions do

```csharp
using ILoggerFactory logging = LoggerFactory.Create(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Debug));
Prompter prompter = new(logger: logging.CreateLogger("LiveAi"));
```

`new Prompter(dataFolder, logger, time)` also takes a `TimeProvider` for the clock of its sessions (the pauses of the web search, the times of prompts).

The logger receives what the library does, not what the AI says: state changes, processes and tool servers that were started, idle processes that were ended, input given to running work and branches (information and warning levels for the notable ones, debug for the routine). Prompts, answers and files are never logged. Without a logger nothing is logged.

## Running a model on this machine

```csharp
// ollama pull gemma4:26b
LocalSetup setup = new() { Model = "gemma4:26b", Contexts = PromptCapabilityContexts.All(16384), WorkspacePath = "/path/to/project" };   // Ollama on http://localhost:11434/v1, as no Server is given

await using IPromptSession session = await prompter.Create(setup);

Console.WriteLine(await session.Request("Which file holds the entry point?"));
```

A model server that is not running can be started by the library, when the environment says how:

```csharp
PromptEnvironment local = new() { LocalServerCommands = new Dictionary<Uri, string> { [LocalSetup.DefaultServer] = "ollama serve" } };
```

The command runs when nothing listens at the address, and ends with the prompter. A server that runs already is used and left alone.

`prompter.ListModels(new LocalSetup { Server = server })` lists the models a server offers (of Ollama the ones that can call tools), and fails as `Connection` when it does not answer. Local sessions drive OpenCode 2.x (`opencode` on the `PATH`, or its path as `LocalCommand` of the environment) over the model server named by `Server` (Ollama on this machine by default; LM Studio, llama.cpp and vLLM speak the same protocol). The setup has to name the model: `Model` runs one whatever the capability is, and `Models = new PromptCapabilityModels { Fast = "small", Balanced = "medium", Strong = "large", Max = "huge" }` runs a different one for each capability of the session, so changing `Configuration.Model` between prompts switches models. `Contexts` is the size of the context window of each capability (`PromptCapabilityContexts.All(16384)` for one size, or a size per capability, with none meaning the window the server runs the model with, which OpenCode then does not know, so it never compacts), which OpenCode needs to know to compact in time and which the server has to run the model with: for Ollama the library makes a model with that window of the one named (`<model>-liveai-ctx<size>`, which costs no copy of the weights and is left out of the listing), because its OpenAI compatible API cannot be told the window per request; for another server it has to be started with the size. The AI works only through the tools of the session (the file tools, `shell` when enabled, your own tools and `ask_user`), exactly as with the other tools. How well it does depends on the model: it must call tools reliably, and a small or heavily quantized model will often not; and on modest hardware a large model is slow (a 26B model that mostly runs on the processor can take minutes for a prompt that calls one tool, and `Test` waits for it). Input sent while a prompt runs is steered into it at its next step, and a conversation can be branched or rewound to any earlier point.

A server takes one prompt at a time, whichever session it is from, as a second one would usually make both slower or push a model out of memory. The others wait in order, with a `PromptWaitingEvent` that says how many come before. Let more run at once when the machine can:

```csharp
prompter.Reconfigure(prompter.Environment with { LocalPrompts = 2 });
```

`LocalServerPrompts` sets another number for single servers, by their address (of which the host and port tell them apart), and `LocalServerStartLimit` how long a server that `LocalServerCommands` starts may take to answer (five minutes by default).

While a tool of a prompt waits for other work (a helper, a background task, a request your tool makes to a session), that work may use the prompt's place.

## How a model is chosen

```csharp
session.Configuration.Model = PromptCapability.Strong;   // Fast, Balanced, Strong or Max
session.Configuration.Effort = PromptEffort.High;             // Low, Medium, High or Max
```

The tools differ in what they offer, so a capability and an effort are all a caller has to say (naming a model is under "Naming the model"). For Claude Code the capabilities are `haiku`, `sonnet`, `opus` and `fable`, for Codex the models its catalog describes by size, for Copilot the Claude and GPT models the account lists, and for a local server the models its setup maps to them. A `ClaudeSetup`, `CodexSetup` or `CopilotSetup` can map them too (`Models = new PromptCapabilityModels { ... }`), for instance when a new model has a name the library cannot place; a mapped model the tool does not offer is passed over with a notice. When a tier does not exist the nearest one is used, the higher on a tie. The effort becomes the reasoning level of the chosen model: the one of the same name, the highest for `Max`, otherwise the levels are spread in order, and a model without one runs as it is. The choice is made when a prompt starts, from the models the tool lists at that moment (kept for a minute), with models the library knows as a fallback when the tool cannot be asked; changing either setting between prompts changes the model for the next prompt. Both are stored with the session.

## Handling failures and cancelling

```csharp
using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(5));

try
{
    Console.WriteLine(await session.Request("Run the whole test suite.", timeout.Token));
}
catch (PromptException exception)
{
    Console.WriteLine($"The AI could not finish: {exception.Message}");
}
catch (OperationCanceledException)
{
    Console.WriteLine("Stopped.");
}
```

Cancelling ends the tool's process and everything it started. Whatever else goes wrong is a `PromptException`, whose `Failure.Kind` says what, such as a session that is not there:

```csharp
IPromptSession project;

try
{
    project = await prompter.Load("0123456789abcdef0123456789abcdef");
}
catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.NotFound)
{
    project = await prompter.Create(new ClaudeSetup());
}
```

## Tools that are not on the PATH

```csharp
Prompter prompter = new("/var/lib/my-app/ai", environment: new PromptEnvironment { ClaudeCommand = "/opt/claude/bin/claude", ClaudeConfigFolder = "/var/lib/my-app/claude" });

IPromptSession session = await prompter.Create(new ClaudeSetup());
IPromptSession resumed = await prompter.Load(session.Id);
```

The environment holds where things are on this machine. It is the prompter's and is not stored with the sessions, so a prompter that loads a session finds the tool where its own environment says (`CodexCommand`, `CodexConfigFolder`, `CopilotCommand`, `CopilotConfigFolder` and `LocalCommand` are the others). `Reconfigure` replaces it for what is created or loaded from then on; a session that is open keeps the one it has.

The tools and the AI's commands get the variables of your application, without the keys and addresses of AI services for the tools. Both can be given others, and `null` removes one:

```csharp
PromptEnvironment environment = new()
{
    ToolVariables = new Dictionary<string, string?> { ["HTTPS_PROXY"] = "http://proxy.example.com:3128" },
    CommandVariables = new Dictionary<string, string?> { ["DATABASE_PASSWORD"] = null, ["CI"] = "1" }
};
```
