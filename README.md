# Live AI

[![NuGet](https://img.shields.io/nuget/v/Markwardt.LiveAi.svg?label=NuGet)](https://www.nuget.org/packages/Markwardt.LiveAi)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Build](https://github.com/Markwardt-Labs/Live-Ai/actions/workflows/build.yml/badge.svg)](https://github.com/Markwardt-Labs/Live-Ai/actions/workflows/build.yml)
![Coverage](.github/badges/badge_linecoverage.svg)

Live AI drives the Claude Code (`claude`), OpenAI Codex (`codex`), GitHub Copilot (`copilot`) and OpenCode (`opencode`, for local models) command line tools from .NET, so the agent loop and sign in stay theirs, also with an API key. A session is a resumable conversation, stored with its configuration, with a workspace folder and a temporary folder, and everything the AI does arrives as one stream of events.

- **Requests:** ask directly, in a queue, mixed into running work, or in a fork, and branch a conversation while it works. Send files and images, typed input, and get typed output under a JSON schema.
- **Tools:** give the AI your own functions, MCP servers, a way to ask the user questions, web search and page reading, images (looking at them, and making and editing them with OpenAI or a local Stable Diffusion), helper delegation, the time and file diffs.
- **Control:** usage and subscription status, a handle for each piece of work, interrupts, going on with work a restart cut off, branching, rewinding and compaction.
- **Files:** the AI reaches files only through the library's file tools, in the session's workspace folder (one you give it, or one the library makes and keeps for the session), in session storage that keeps its data in memory and moves what does not fit to files in the background, and in a temporary folder outside the workspace that commands reach, and has no shell unless you enable one.
- **Local models and tests:** run local models through OpenCode, and test your code with the fakes in `Markwardt.LiveAi.Testing`.

Built on .NET 10 with one dependency, `Microsoft.Extensions.Logging.Abstractions`; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

## Installing

```sh
dotnet add package Markwardt.LiveAi
```

Two more packages go with it: [Markwardt.LiveAi.Speech](Speech/README.md) turns recorded speech into text on this machine, and [Markwardt.LiveAi.Files](Files/README.md) is a program for workspaces on another machine or in a container.

The command of each tool you use must be installed: `claude`, `codex` and `copilot` signed in (or given an API key or token), `opencode` (2.x) with a model server such as Ollama running for local models.

## Getting started

```csharp
IPrompter prompter = new Prompter();

// ClaudeSetup, CodexSetup, CopilotSetup or LocalSetup (models on this machine or the network) name the tool
IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = "/path/to/project" });
session.Configuration.Model = PromptCapability.Strong;        // how capable the model should be
session.Configuration.Effort = PromptEffort.High;             // how hard it should work
// or name them: PromptModelTarget.Named("opus"), PromptEffortTarget.Named("xhigh") (prompter.ListModels says what there is)

Console.WriteLine(await session.Request("Which file holds the entry point?"));
string id = session.Id;
await session.DisposeAsync();

// Later, possibly in another process: the conversation comes back with its workspace and its configuration.
await using IPromptSession resumed = await prompter.Load(id);
Console.WriteLine(await resumed.Request("And what does it do?"));
```

The library picks the model and its reasoning level in the background from a general capability and effort, or runs the model, version and level a caller names from the list `ListModels` gives. The setup carries only what a session of the tool needs (an API key, which is stored with the session in plain text in a file only the current user can read, unlike one of the environment, and the workspace), what a session starts with is the `PromptSessionOptions` beside it, where the tools are is the `Environment` of the prompter, and the identifier alone is enough to load or delete a session.

## Documentation

| File | Covers |
| --- | --- |
| [Docs/Api.md](Docs/Api.md) | Shape and flow of the public API |
| [Docs/Usage.md](Docs/Usage.md) | Runnable usage examples |
| [Docs/Architecture.md](Docs/Architecture.md) | High-level design decisions |
| [Docs/Project.md](Docs/Project.md) | Repository tooling: scripts, publishing, CI |
| [Docs/Components/](Docs/Components) | One file per complex internal component |
