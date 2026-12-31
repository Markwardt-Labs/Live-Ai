# Testing fakes

`FakePromptSession`, `FakePrompter` and `FakePrompt` are in the library's own package, under `Markwardt.LiveAi.Testing`, so code that uses the library can be tested with them and there is no second package to keep in step.

## The session

The fake session builds the real `PromptRequester` over an executor of its own. The executor does what the real session's does around a prompt: validates the schema and the options of a request, fails a prompt whose last message does not follow its schema (a script cannot be asked to correct it), has the same state, the event stream, `Send` and modes as the real session (a mixed request is answered with the last message of the next turn's script, a fork request runs on a copy that is thrown away, and a direct request needs the session to be waiting), takes the turn so that scripted turns run one at a time, records the prompt as a `FakePrompt` with the settings it ran with, takes the next scripted answer, passes the events on (adding up usage), and handles interruption. With `ReadsSteeredInput` off, input sent while it works waits for the next work, as input does that a real AI had not taken when the prompt ended. An answer is a function from the prompt and a token to a sequence of events, so scripts can fail, hang until cancelled or be computed. Answers are used in order; when the queue is empty the responder is asked, and without one the prompt fails with a message that shows it.

The configuration is the real settings object with its checks, so a value that is not allowed throws where it is assigned and instructions that are blank mean none; the executor works from a copy taken when the prompt starts, as in the real session. A branch copies the configuration, the script and the conversation, and gets a new identifier; a branch at an entry (and a rewind to one) keeps the turns through the one the entry belongs to, by counting the same positions that the history reports, and fails for an entry that is not in the conversation. Notes that were told are delivered with the next prompt and recorded on it (`FakePrompt.Notes`); a compaction is counted (`Compactions`) and changes nothing; the context a read reports is whatever the test set in `Context`. A disposed session that the fake prompter loads is brought back the same way, keeping its identifier. The history is made from the prompts and what was answered, one record each, and goes through the same paging as the real one.

`EndTask` reports the end of a background task and, when the session allows it, gives it to the AI as input.

## What is not faked

Nothing is stored, no process or port is started and no folder is made, so the conversation lives in the fake object and a persistent process, a shell and the file tools have nothing to do; a test that needs them uses a script as the command line tool, as the integration tests of this repository do.

The fake prompter makes the same kind of session whatever options it is given (it reads only the API key and the workspace from them, and starts the configuration of the session with the one of its environment, as the prompter does) and records the setups in `Created` and `Tests`; its `Environment` is only stored, since no tool is started. A fake prompt records the model and effort targets it ran with, and the fake session reports `Provider` as `Fake` and, from each prompt on, a model named after the capability (`Fake Max`) with the effort as `Effort`, pushing a `PromptDescriptorsEvent` when they change. Models are not faked: the targets are only recorded, since choosing a model is the library's business with a real tool.

Branches of a session a `FakePrompter` made are kept by it too, so they can be loaded, moved and deleted like the real library's. `ForkFinished` branches like `Fork`, and `GrantReadAccess` only records the folder, which `SharedFolders` tells. A failure of a kind is scripted with `Fail(PromptFailure)` on a session and `FailTests(PromptFailure)` on the prompter. `FakePrompter.Models` is what `ListModels` answers for a setup (nothing by default), and `FakePrompter.Resolutions` what `Resolve` answers (by default what was asked for).

`Switch` of a fake session changes the provider it reports, and the key when the setup has one; what was recorded stays, and no handover is made.

## The suite across providers

`ProviderSuiteTests` is one set of tests for what every provider has to do the same way (resume, interrupt, also of a tool that ignores it and of a compaction, long tool results, steering, fork, rewind, history, delete, moving between providers, structured output (also wrong answers), no inherited key or address, a crash in the middle of a prompt, nothing left running or waiting however a prompt ends or when the application is killed, the end of background tasks and what the AI is told of lost work, helpers of the same and of another provider, and only the library's tools for the model), run once per provider. A new provider is not done until it passes all of it. A `ProviderHarness` is what a test knows of a provider: its engine and setup, and the conversation the AI was last given, which a marker in each prompt makes comparable across tools and which also tells the model what to do. Cases of helpers, questions and a search of the application's own call the served tool directly, since a stand-in cannot call tools; with the installed tools the model makes the question and search calls too. Notes to the user are Claude's alone and are tried for it only. A marker can also make the model refuse the sign-in, fail once and be retried, or fail the compaction.

The case of a killed application runs `HostProgram`, an entry point of the test assembly (`dotnet Markwardt.LiveAi.Tests.dll <file>`), as a process of its own, kills that alone, and expects every process below it to end. A stand-in is then made to ignore all but a kill and to start something that does too, and the model of an installed tool stops answering.

By default the harnesses are stand-ins, which keep their conversations in the tool's own file format so that resuming and branching can be seen (Copilot's is a program in the test assembly, since its messages are framed by length). A stand-in accepts any setting, so the same tests also run against the installed tools, with `ScriptedModel` as the model on this computer:

```
LIVEAI_REAL_TOOLS=1 dotnet test Tests/Tests.csproj --filter FullyQualifiedName~ProviderSuiteTests
```

Run it after each update of a tool. `LIVEAI_REAL_TOOLS` can also name some of them (`claude`, `codex`, `local`, `copilot`), and `LIVEAI_CLAUDE_COMMAND`, `LIVEAI_CODEX_COMMAND`, `LIVEAI_OPENCODE_COMMAND` and `LIVEAI_COPILOT_COMMAND` pick another installation. It needs no account and costs nothing: each tool gets a home folder of its own and a proxy that leads nowhere, so nothing can leave the computer. It was last run against Claude Code 2.1.358, Codex 0.147.0 and 0.180.0 and OpenCode 2.2.5 and Copilot CLI 1.0.129. The installed Copilot is given the fake model as a provider of the session, a `gh` that fails and no keychain, so it finds no account.

## Recorded transcripts

A stand-in proves only what the library does with what we believe a tool sends. `Tests/Transcripts/<tool>/` therefore holds what the installed tools really sent and were sent, one file per `TranscriptScenario`, with the command line and the events the library made of it. `TranscriptTests` plays each file back to its engine and compares the events and everything the library sends, so a change in either shows.

`Scripts/Record.cs` makes them and is run by hand, after an update of a tool or a change to what is sent to one:

```
dotnet run Scripts/Record.cs -- --fake
```

With `--fake` the tools run against `ScriptedModel` with a home of their own, as in the suite, and need no account; the committed files are made this way. Without it the signed in accounts are used, and only the scenarios a real model can be asked to do are recorded. Paths, identifiers, times, names and account details are replaced before a file is written, and a test fails for what looks like one that was left. Look over the changes all the same.
