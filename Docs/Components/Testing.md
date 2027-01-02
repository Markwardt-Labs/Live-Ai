# Testing fakes

`FakePromptSession`, `FakePrompter` and `FakePrompt` are in the library's own package, under `Markwardt.LiveAi.Testing`, so code that uses the library can be tested with them and there is no second package to keep in step.

## The session

The fake session builds the real `PromptRequester` over an executor of its own. The executor does what the real session's does around a prompt: validates the schema, the files and the options of a request before anything happens, fails a prompt whose last message does not follow its schema (a script cannot be asked to correct it), has the same state, events, `Send` and modes as the real session (a mixed request is answered with the last message of the next turn's script, which is reported as a call of `respond` too unless details are off, a fork request runs on a copy that is thrown away, a direct request needs the session to be waiting, and a queued one waits for that), takes the turn so that scripted turns run one at a time, records the prompt as a `FakePrompt` with the settings it ran with, takes the next scripted answer, passes the events on (adding up usage), and handles interruption. Input sent to running work is taken into it (`FakePrompt.Steered`) and into the history. With `ReadsSteeredInput` off, input sent while it works waits for the next work, as input does that a real AI had not taken when the prompt ended. An answer is a function from the prompt and a token to a sequence of events, so scripts can fail, hang until cancelled or be computed. The sequence of `ReplyWith` is read on another thread, so that a stop does not wait for one that is busy. Answers are used in order; when the queue is empty the responder is asked, and without one the prompt fails with a message that shows it.

The configuration is the real settings object with its checks, so a value that is not allowed throws where it is assigned and instructions that are blank mean none; the executor works from a copy taken when the prompt starts, as in the real session. A branch copies the configuration, the script and the conversation, and gets a new identifier; a branch at an entry (and a rewind to one) keeps the turns through the one the entry belongs to, on the provider it ran on, and fails for an entry that is not in the conversation. Notes that were told are delivered with the next prompt and recorded on it (`FakePrompt.Notes`); a compaction is counted (`Compactions`) and changes nothing; the context a read reports is whatever the test set in `Context`. A disposed session that the fake prompter loads is brought back the same way, keeping its identifier but not what the application had plugged in (`Transient`). Labels, `Read`, `LoadOrCreate` and `Prune` work as in the library, over the clock of the prompter; an idle release is checked and stored, and has no process to end. The history is made from the prompts, the running one included, and what was answered, one record each, and goes through the same paging as the real one.

`CallTool` runs a tool of the application through the real `PromptToolRunner`, at any time and with or without a prompt, and reports the call, its output and its result. `WriteOutput` reports output of a task or a scripted call.

Work that was under way when a fake session was disposed of is told by the session the fake prompter loads (`Unfinished`), and local sessions of one fake prompter share the places of their server, over the same code as the real ones.

Each MCP server of the application's is reported as connected with the first prompt that has it, or as failed after `FailServer`; none is started or reached, and neither is a local model server. `IsDetailReported` leaves the same events out as in a real session.

`EndTask` reports the end of a background task. As in the real session, ends the AI did not hear of become input once the session is waiting and allows it, and an interrupt drops those from before it. The temporary sessions of `Ask` and of fork requests do not go on with them.

## What is not faked

Nothing is stored, no process or port is started and no folder is made, so the conversation lives in the fake object and a persistent process, a shell and the file tools have nothing to do; a test that needs them uses a script as the command line tool, as the integration tests of this repository do.

The fake prompter makes the same kind of session whatever setup it is given (a session reads only the API key and the workspace from it, and starts the session with the options, as the prompter does) and records the setups in `Created` and `Tests`; no tool is started. `Ask` makes a session of the same kind, which `OnCreate` scripts, and keeps it in `Asked` and not in `Sessions`, closed. A question without a script fails in its result, since `Ask` throws nothing for it. It refuses what the prompter refuses: a setup, environment or options that cannot be used (`Test` gives a failed result for the first two), a workspace folder that is not there, a key of the environment that is gone at a load, and loading or moving a session that is open. `Delete` closes an open one. A fake prompt records the model and effort targets it ran with, and the fake session's `Model` is, from each prompt on, one named after the capability (`Fake Max`) with the effort asked for, with a `PromptModelEvent` when it changes. Models are not faked: the targets are only recorded, since choosing a model is the library's business with a real tool.

Branches of a session a `FakePrompter` made are kept by it too, so they can be loaded, moved and deleted like the real library's. `Fork` takes the same options as the real one, and `GrantReadAccess` only checks and records the folder, which `SharedFolders` tells. A failure of a kind is scripted with `Fail(PromptFailure)` on a session and `FailTests(PromptFailure)` on the prompter. `FakePrompter.Models` is what `ListModels` answers for a setup (nothing by default), `ImageModels` the same for an image setup, and `FakePrompter.Resolutions` what `Resolve` answers (by default what was asked for).

`FakePrompter.Accounts` runs the real sign-in object over a flow the test ends, so codes, states, expiry and cancelling behave as in the library, and touches no folder: an account is there once it was signed in to or `Set`. `FakePrompter.Tools` are all installed unless a test says otherwise, and `GetStatus` finds one too old when its `Version` is below `LowestVersion`.

`Switch` of a fake session changes the provider it reports, and takes the key as the library does; what was recorded stays, and no handover is made.

## The contract of sessions

`SessionContractTests` holds what a session does whether it is fake or real, and runs every case against both: the fake prompter, and the real one over the stand-in for Claude Code. A `SessionHarness` is what a case knows of either, with the markers of the suite below to say what the AI does. A difference between the two is a fault, of whichever does not do what the documentation says. A behaviour that both have belongs here and not in the tests of the fake, which cover only its scripting and what it records.

`LocalPlacesTests` holds the cases in which prompts on a local server could wait for each other. It calls the tools on the server the session offers them on, as the AI would, so that an interrupt reaches them.

## The suite across providers

`ProviderSuiteTests` is one set of tests for what every provider has to do the same way (resume, interrupt, also of a tool that ignores it and of a compaction, long tool results, images and text files of a tool's result, output of a running tool and of a background task, the state of external servers, working without details, steering, also just as a prompt ends and where the tool refuses it, fork, rewind, history, delete, a single question that leaves nothing however it ends, moving between providers, structured output (also wrong answers), no inherited key or address, a crash in the middle of a prompt and right before one, the end of an idle process and the prompt after it, a prompt after a failed one, the context after a compaction and after a change of model, nothing left running or waiting however a prompt ends or when the application is killed, going on with the work of a killed application, a stop with a deadline, a model for one prompt, the end of background tasks and what the AI is told of lost work, helpers of the same and of another provider, and only the library's tools for the model), run once per provider. A new provider is not done until it passes all of it. A `ProviderHarness` is what a test knows of a provider: its engine and setup, and the conversation the AI was last given, which a marker in each prompt makes comparable across tools and which also tells the model what to do. Cases of helpers, questions and a search of the application's own call the served tool directly, since a stand-in cannot call tools; with the installed tools the model makes the question and search calls too. Notes to the user are Claude's alone and are tried for it only. Input is refused by the stand-ins alone, since no installed tool can be made to, and not by Claude's, as Claude Code takes any. A marker can also make the model refuse the sign-in, fail once and be retried, or fail the compaction.

The case of a killed application runs `HostProgram`, an entry point of the test assembly (`dotnet Markwardt.LiveAi.Tests.dll <file>`), as a process of its own, kills that alone, and expects every process below it to end. A stand-in is then made to ignore all but a kill and to start something that does too, and the model of an installed tool stops answering.

By default the harnesses are stand-ins, which keep their conversations in the tool's own file format so that resuming and branching can be seen (Copilot's is a program in the test assembly, since its messages are framed by length). A stand-in accepts any setting, so the same tests also run against the installed tools, with `ScriptedModel` as the model on this computer:

```
LIVEAI_REAL_TOOLS=1 dotnet test Tests/Tests.csproj --filter FullyQualifiedName~ProviderSuiteTests
```

Run it after each update of a tool. `LIVEAI_REAL_TOOLS` can also name some of them (`claude`, `codex`, `local`, `copilot`), and `LIVEAI_CLAUDE_COMMAND`, `LIVEAI_CODEX_COMMAND`, `LIVEAI_OPENCODE_COMMAND` and `LIVEAI_COPILOT_COMMAND` pick another installation. It needs no account and costs nothing: each tool gets a home folder of its own and a proxy that leads nowhere, so nothing can leave the computer. It was last run against Claude Code 2.1.358, Codex 0.147.0 and 0.180.0, OpenCode 2.2.5 and Copilot CLI 1.0.129. The installed Copilot is given the fake model as a provider of the session, a `gh` that fails and no keychain, so it finds no account.

## Recorded transcripts

A stand-in proves only what the library does with what we believe a tool sends. `Tests/Transcripts/<tool>/` therefore holds what the installed tools really sent and were sent, one file per `TranscriptScenario`, with the command line (the content of the files it names in place of their paths) and the events the library made of it. `TranscriptTests` plays each file back to its engine and compares the events and everything the library sends, so a change in either shows.

`Scripts/Record.cs` makes them and is run by hand, after an update of a tool or a change to what is sent to one:

```
dotnet run Scripts/Record.cs -- --fake
```

With `--fake` the tools run against `ScriptedModel` with a home of their own, as in the suite, and need no account; the committed files are made this way. Without it the signed in accounts are used, and only the scenarios a real model can be asked to do are recorded. Paths, identifiers, times, names and account details are replaced before a file is written, and a test fails for what looks like one that was left. Look over the changes all the same.
