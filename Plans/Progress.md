# Implementation brief and log

## Brief for whoever implements an item

- Read `AGENTS.md` (all rules apply), the items of `Plans/Plan.md` you were given plus its introduction, and this log. `Plans/T3CodeFindings.md` has background.
- Implement the items completely: code, tests (xUnit, Moq), `Core/src/Testing` fakes, `Docs/`, XML doc comments. Never use the em dash character. Pre-release: replace old API outright, no shims.
- Never run git commands that change history or branches (commit, switch, checkout, branch, rebase, merge, push, pull, stash).
- Finish with the Verification steps of `AGENTS.md`, in order. All tests must pass and the build must have no warnings. Never weaken or delete a test just to make it pass. Keep shell calls short (under 2 minutes, or in the background with task_wait).
- Where the plan says **Verify** or "still to check", check against the installed tool with a fake model and fake tool server on this machine when possible (claude, codex 0.180.0 and 0.147.0 under `~/.codex/packages/standalone/releases/`, opencode). Never send a prompt to a real account. Use an isolated config folder or HOME and `mktemp -d` folders, and leave no process running.
- Append a short section to the log below when done: what was built, decisions you made where the plan was silent or wrong, and what stays unverified or unfinished. Be honest about gaps.

## Baseline (2026-12-30)

Before any change: format clean, build clean, 1967 tests passed.

## Log

### 2026-12-30: items 1 and 2

Built:
- Item 1: `tools.view_image=false` gone, trust written as `projects={"<path>"={trust_level="untrusted"}}`, `historyMode: "legacy"` with `experimentalApi`.
- Item 2: Claude server `timeout`; a token per tool call (`notifications/cancelled`, interrupt, end of prompt); steered input kept until the provider records it (new `Read` engine event), otherwise queued again with its notes; usage reported before a failure or interrupt; Codex limit updates merged (`CodexWindows`) and raised as `PromptWindowsEvent`.
- `FakePromptSession.ReadsSteeredInput`; tests and docs. 1991 tests pass.

Decisions where the plan was silent or wrong:
- Claude: an interrupt sends `cancel_async_message` for unread input first, or Claude records it before the kill and it appears twice.
- OpenCode keeps undelivered input in the session inbox and runs it later by itself: it is deleted from the inbox before being queued again, and opening a stored session empties its inbox.
- Codex accepts `turn/steer` and drops it on interrupt, so acceptance does not count as arrival. Notes are injected only after acceptance. Repeated token counts are counted once.
- Input from a tool (images) is dropped, not re-run, when the prompt is interrupted or fails.

Checked with a fake model and tool server on Claude 2.1.358, Codex 0.180.0 and 0.147.0 and OpenCode 2.2.5, including a 330 s tool call on Claude. The `cancel_async_message` path is covered by that run and a stand-in test.

Gaps:
- After a failure (not an interrupt) Claude and OpenCode start the waiting input themselves before the library can stop it, so it can be in the conversation twice.
- Usage is still lost when the caller cancels the prompt's token. OpenCode reports no tokens for an interrupted step.
- Codex `historyMode: "legacy"` is experimental; if it goes, the history reader and fork must learn the paginated format.
- Partial `account/rateLimits/updated` messages were only tried with a stand-in (the real tool sent full ones). Nothing was tried against a real account.

### 2026-12-30: items 3 and 4

Built:
- Item 3: `IProviderDefinition` with `ClaudeDefinition`, `CodexDefinition` and `LocalDefinition` in `Core/src/Internal/Providers`; the only switch from setup type is in its `Factory`. Behavior unchanged. Item 5 can make helpers of another provider from these.
- Item 4: `Tests/src/Integration/ProviderSuiteTests.cs` over `ProviderHarness` (`ClaudeStandIn`, `CodexStandIn`, `OpenCodeStandIn`, `InstalledTool` with `ScriptedModel`). Opt in with `LIVEAI_REAL_TOOLS=1`; see `Docs/Components/Testing.md`. Later items add their behaviour there: the marker in a prompt says what the model does.

Faults the real tools showed, fixed:
- OpenCode 2.2.5 offered its `skill` tool to the model despite deny-all: the plugin is switched off.
- OpenCode registers MCP tools about 100 ms after reporting `connected`, so a first prompt after a start could have no tools: opening waits 500 ms more. This is a margin, not a signal; no endpoint says the tools are registered.
- OpenCode `session export` of a deleted session exits with an error on 2.2.5: history is now empty, as with the others.

Decisions and notes:
- Claude Code always offers `DeferredToolPlaceholder`, which the lockdown check allows, as it does Codex's three MCP resource tools.
- Codex 0.147.0 ignores `openai_base_url` given before the subcommand, so the harness gives it last. The library sets its own `-c` options after `app-server`, so it is not affected.
- The suite does not cover `ForkFinished`, `Compact`, `Move` or attachments, and runs the real tools without a shell or web.
- Nothing was tried against a real account.

### 2026-12-30: item 5

Built:
- `PromptHelper` and `PromptDelegation`; `Configuration.Helpers` and `Configuration.Delegation`, stored with the session (added fields, so no new layout version) and kept by forks. `delegate` takes `helper`, offered with the choices' names and descriptions.
- `IPromptToolService.Route` (given by the prompter from `IProviderDefinition`) creates and removes a helper on the choice's provider. Fakes need no change of their own, since they share `PromptSessionSettings`.
- Unit tests, and suite cases for each provider with a helper on the same and on the next provider. 2074 tests pass; the suite also passes with `LIVEAI_REAL_TOOLS=1` (Claude 2.1.358, Codex 0.180.0, OpenCode 2.2.5) and Codex 0.147.0.

Decisions where the plan was silent or wrong:
- `PromptHelper.Model` and `Effort` default to Balanced and High.
- A choice's missing API key is filled from the environment each time the helper runs, and not stored.
- `PromptEnvironment` has no default for the two settings.
- A choice of the session's own provider can be given the conversation; the fork then runs with the choice's setup, model and effort.

Gaps:
- A failed helper's usage was already counted (item 2). It is still lost when the helper is cancelled (the item 2 gap).
- The suite calls the served `delegate` tool itself and does not have the model call it, and checks no token counts (a unit test does).
- What a helper's session says about its model choice (notices) is not shown to the caller.
- Nothing was tried against a real account.

### 2026-12-31: items 6 and 7

Built:
- Item 6: `ShellOutput` keeps 16 KB of the start and a rolling 48 KB of the end, `ShellLine` caps a line at 8 KB and drops the earlier states of a redrawn one. `ResultLimit` cuts every tool result at 250,000 characters in the tool server; each tool's own limit is set far above it (`_meta["anthropic/maxResultSizeChars"]`, `tool_output_token_limit`, `tool_output`).
- Item 7: a 10 s deadline on `Interrupt` (session `TimeProvider`), also for `Compact`. `IPromptProcess.Interrupt` returns `false` when there is nothing to ask yet, and the work is cancelled at once.
- Suite: a long tool result, an interrupt of a frozen tool, an interrupted compaction. 2097 tests pass; with `LIVEAI_REAL_TOOLS=1` (Claude 2.1.358, Codex 0.180.0, OpenCode 2.2.5) and for the provider suite on Codex 0.147.0 too.

Decisions where the plan was silent or wrong:
- At the deadline the process is ended first, so that the tokens it used are still read; the token is cancelled 2 s later only if the work goes on.
- Codex and OpenCode remember an interrupt made between sending a turn and the tool taking it, instead of being killed.
- An interrupted `Compact` returns normally and publishes `PromptInterruptedEvent`.
- The fakes in `Testing/` need no change: their compaction is instant and they run no tool.

Gaps:
- Claude Code needed no `MAX_MCP_OUTPUT_TOKENS` at about 200,000 characters; longer results (up to the 250,000 limit) and non-ASCII text were not tried against the real tools.
- That tokens are counted for a turn ended at the deadline has no test of its own.
- Nothing was tried against a real account.

### 2026-12-31: item 8

Built:
- `Scripts/Record.cs` (with `--fake`), 42 transcripts in `Tests/Transcripts` (14 scenarios for each of claude 2.1.358, codex 0.180.0, opencode 2.2.5), and `TranscriptTests`, which replays them.
- `PromptToolSupport` and `PromptToolVersion`: `--version` once per engine, read again before a refusal. `PromptTestResult.Version`, `LowestVersion`, `TestedVersion`; an older tool is refused by `Test` and by a prompt. Supported: Claude 2.1.355 to 2.1.358, Codex 0.147.0 to 0.180.0, OpenCode 2.2.5.
- `PromptTrace`: at `Trace` level, direction, type and size of each message of a conversation's process.

Decisions where the plan was silent or wrong:
- The committed recordings are all made with the fake model; no real account was used.
- No flag needs a version above the lowest yet, so none is left out. `PromptEngineStart.ToolVersion` is there for item 13.
- Test stand-ins answer `--version` with nothing unless their script handles it.

Gaps:
- A fake model says what we tell it to, so the failure recordings show how each tool reports the HTTP answers the fake model gives, not what real accounts answer (items 9 and 10).
- The real-account mode of the script has not been run.
- One-off processes (test, model listing, limits, branching) are not traced or recorded.


### 2026-12-31: items 9 and 10

Built:
- `PromptFailure` and `PromptFailureKind` on `PromptSessionException`, `PromptFailureEvent` and `PromptTestResult` (`Error` is now its message), mapped by each engine from structured fields only.
- Claude Code's error messages are no longer reported as replies, and a failed compaction is a failure.
- `PromptRetryEvent`, `PromptModelChangedEvent`, ending at once on a usage limit or a failed sign-in, the 10 minute retry budget on `TimeProvider` (turns and `Compact`), OpenCode retrying instead of failing on the first retry, and the chosen model set again after a refusal.
- Fakes: `FakePromptSession.Fail(PromptFailure)`, `FakePrompter.FailTests(PromptFailure)`. Suite cases for a refused sign-in, a retry and a failed compaction; transcripts re-recorded, now with the failure of each event.
- All 2220 tests pass; the provider suite also passes with `LIVEAI_REAL_TOOLS=1` (Claude 2.1.358, Codex 0.180.0, OpenCode 2.2.5) and on Codex 0.147.0.

Decisions where the plan was silent or wrong:
- `Test` of Codex goes through the app server with an ephemeral thread, as `codex exec --json` reports errors only as text. The parsing of `exec` lines and its `Parse_*` unit tests were removed with it; `CodexEngine.Parse` throws.
- Codex gives no attempt number, so the process counts. An HTTP status on Codex's connection errors maps 401, 429 and 503/529 too.
- A Claude retry without a status is `Connection`, and so is an otherwise unknown failure after it.
- OpenCode's other plan limits stay `Unknown`. A refused old version is `ToolMissing` with the code `unsupported_version`.
- A local command's error output in Claude Code (`local_command_source`) is left out like an API error message.
- The suite's retry case asserts a retryable failure, not a kind: Codex 0.147.0 does not retry a 429.

Gaps:
- Nothing was tried against a real account.
- The fake model cannot produce a `rate_limit_event`, a model change or a refusal, so those shapes come from T3 Code and are only tested with made up lines. The same holds for reset times.
- Codex 400 errors and failed compactions arrive as `other`, so they are `Unknown`.
- `opencode run` against a server that cannot be reached reports nothing, so `Test` waits until cancelled.

### Note for item 20 (from the user, 2026-12-31)

Copilot CLI is installed on this machine and signed in with a paid plan. After implementing the Copilot provider, test it against it for real (this replaces the "never a real account" rule for Copilot only): the plan's "Still to check" points included. Keep real prompts small and few, use a cheap model where the test allows, use temporary workspaces, and delete the sessions the tests create. Never record account details in the repository.

### 2026-12-31: items 11, 12 and 13

Built:
- Item 11: `PromptQuestion`, `PromptQuestionOption` and `PromptAnswer`; `PromptAsker` takes and returns them, and `ask_user` takes options. The answer is checked against the question.
- Item 12: `IPromptSearch`, `PromptSearchResult` and `Transient.Search`; every search is a `search_web` call of `liveai` with `{"query": ...}`, live and in the history (Codex's history now holds searches).
- Item 13: `--thinking-display summarized`; `ClaudeThinking` (made per process by `IPromptEngine.CreateReader`) raises the notice for an empty block and turns notes into messages, and the history does the same.
- Suite cases for a search service and a question on every provider and a note on Claude; Claude transcripts re-recorded (they hold the command line). 2260 tests pass; the suite also passes with `LIVEAI_REAL_TOOLS=1` (Claude 2.1.358, Codex 0.180.0, OpenCode 2.2.5) and on Codex 0.147.0.

Decisions where the plan was silent or wrong:
- With options, one answer is needed (a label, or own words when allowed); with `AllowsMultiple` none is fine too. `AllowsOther` is true unless the AI says otherwise, and always without options. A wrong answer is the tool's error.
- "Follows another thinking block" is taken as directly follows.
- Codex gives no query when a search starts (checked, both versions), so the call is reported when it ends. Opening a page is a search to Codex too, and is reported with the address as the query.
- A note is also sent as one delta, so a caller that shows only deltas sees it.
- The flag is not left out for any version: 2.1.355, the lowest supported, takes it (checked).

Gaps:
- Nothing was tried against a real account, so Fable's thinking is still unchecked, and notes were only made by the fake model.

### 2026-12-31: items 14, 15 and 16

Built:
- Item 14: `PromptSchema` (the library's validator, `$ref` loop refusal, removal of `null` for left out properties, `Bare`), a check of every final reply and `respond` answer with two correction turns, Codex `FormatSchema` giving none for a schema strict mode refuses (then asked in the prompt) and letting optional properties be `null`, and Claude's `structured_output_retry_exhausted` as a wrong answer. `PromptJson.Output` now moves `$ref`s when it wraps a type, which were broken for recursive wrapped types.
- Item 15: `PromptUsage.CostUsd` removed, with all that read and summed it.
- Item 16: `IToolVariables` per provider (held by its definition, applied by the engine at every start), `BaseUrl` on `ClaudeSetup` and `CodexSetup`, `ClaudeBaseUrl` and `CodexBaseUrl` on the environment, `CLAUDE_CODE_PROVIDER_MANAGED_BY_HOST` with a key, `OPENCODE_PASSWORD`.
- Suite cases: a dictionary schema, a wrong answer that is corrected and one that never is, and no inherited key or address in a tool's process. Transcripts re-recorded (fake model). The real tools in the suite are now given the fake model as `BaseUrl`.
- 2341 tests pass; the provider suite also passes with `LIVEAI_REAL_TOOLS=1` (Claude 2.1.358, Codex 0.180.0, OpenCode 2.2.5) and on Codex 0.147.0.

Decisions where the plan was silent or wrong:
- With a schema, a message is held back until the next one, a tool call or the end of the turn shows whether it is the answer. A wrong answer stays visible as a message before the corrected one.
- A `null` that may be left out is removed for every provider, not only Codex. A `$ref` that leads nowhere within the schema is refused too.
- `FakePromptSession` fails a wrong scripted answer at once, as a script cannot be asked to correct it.
- Added to the plan's lists: for Claude `ANTHROPIC_CUSTOM_HEADERS`, `_UNIX_SOCKET`, `_PROFILE`, `_FEDERATION_RULE_ID`, `_IDENTITY_TOKEN(_FILE)`, `_ORGANIZATION_ID`; for Codex the `OPENAI_FEDERATION_RULE_ID` and `OPENAI_IDENTITY_TOKEN_*` variables. `CODEX_ACCESS_TOKEN` signs in to a ChatGPT plan and is kept. The OpenCode list is the key and token variables of models.dev as of today, so it needs refreshing now and then.
- A helper choice with a key of its own is not given the environment's address, so a stored key never goes to a server named later.

Gaps:
- Nothing was tried against a real account. Whether OpenAI takes every schema that is not refused beforehand (a `$ref` to a property, say) is unchecked; a refusal would fail the turn.
- That a key in Claude's `settings.json` loses to the setup's was checked when the plan was written and not again. Without a key, such settings also override `BaseUrl`.
- Codex's `-c openai_base_url` is not given to `codex debug models --bundled`, which only reads what is built in.
- Two frozen Codex stand-ins from a test run before this work were found still running and were ended. The runs made here left none, but a suite test that freezes a tool may leave it behind if the test host dies.

### 2026-12-31: item 17

Built:
- `IPromptSession.Switch(setup)` (and on `FakePromptSession`, which only changes the provider and key). The link holds a chain of segments (`earlier`, `retired`, `handover`, `since`, `received`, `isMoved`; layout 6). History, fork, rewind, move, delete and helpers cover the chain; `PromptHistoryPoint` has a `Part`.
- `PromptHandover` (budget and ranking), `PromptChain` (splits and cleans the history at the handovers), `history.md` in the session storage, `IPromptEngine.Materialize` (Claude).
- `share_context` now works for a helper of another provider.
- The stand-ins of the suite keep the whole text of an input, as the tools do. Suite cases for moving, moving back, a failed first prompt, rewind, fork, delete, helpers. 2392 tests pass; the provider suite also passes with `LIVEAI_REAL_TOOLS=1` (Claude 2.1.358, Codex 0.180.0, OpenCode 2.2.5) and on Codex 0.147.0.

Decisions where the plan was silent or wrong:
- The handover is part of the prompt's text, not a note: Codex gives notes developer authority, and only the text is in every provider's history.
- A session that is not waiting, or has a running task, refuses at once with `PromptSessionStateException`.
- A provider is returned to only if the AI got the handover there; otherwise it starts a new conversation.
- A rewind keeps the conversations it drops, to delete them with the session. Delete now also removes what earlier rewinds left, and keeps what another session refers to.
- A model or effort level named for one provider is not restored on moving back.

Gaps:
- Nothing was tried against a real account, so how well a real model takes a handover is unchecked.
- The window is known only for some models (mostly local ones); otherwise 16,000 tokens. The size of a conversation that is resumed is not subtracted from it.
- Token counts are estimated from bytes. Compaction summaries were not looked at for copies of a handover.

### 2026-12-31: items 18 and 19

Built:
- Item 18: `PromptTaskEvent` and `PromptTaskOutcome`; `Configuration.IsTaskFollowUpAllowed` (off, stored); the running and the stopped tasks and why the library ended a turn are stored with the session (added fields, no new layout version) and told to the AI as notes until a prompt delivers them. `FakePromptSession.EndTask`.
- Item 19: the Perl waiter of a tool's process (not of a shell command) is given the program's id and ends the group when that is no longer its parent; `ProcessJob` (job object) on Windows. `HostProgram`, an entry point of the test assembly, is the process the suite kills.
- 2413 tests pass; the provider suite also passes with `LIVEAI_REAL_TOOLS=1` (Claude 2.1.358, Codex 0.180.0, OpenCode 2.2.5) and on Codex 0.147.0. Without the safeguard the kill case fails for the Claude and Codex stand-ins and the installed Claude Code.

Decisions where the plan was silent or wrong:
- A task that ended during a turn whose reply did not take it up also starts a turn (with the setting on), once the session is waiting. An interrupt keeps what had ended by then from starting one.
- `Interrupt` while the session is waiting still returns `false` and stops no task.
- Task identifiers go on from the stored ones after a load. A fork is not told of tasks that run in its original.
- Removed a stale mention of costs in `Docs/Api.md` (item 15).

Gaps:
- The Windows job object was not run, only compiled. macOS was not tried.
- The program's death is noticed within a second or two, not at once. A process that leaves the tool's group is not ended.
- An interrupt's or the library's note is lost only if the program dies before the stored file is written in the background.
- Nothing was tried against a real account.

### 2026-12-31: item 20 (GitHub Copilot)

Built:
- `CopilotSetup`, `PromptProvider.Copilot`, `CopilotCommand`, `CopilotConfigFolder`, `CopilotApiKey`; `CopilotEngine`, `CopilotProcess`, `CopilotConnection`, `CopilotHome` (raw JSON-RPC, no SDK), with the shared work of the earlier items. A stand-in (a program in the test assembly), the shared suite, 14 transcripts, unit tests and docs. No package changed.
- 2514 tests pass; the provider suite also passes against the installed tools (`LIVEAI_REAL_TOOLS=1`, 201 tests, Copilot 1.0.129 among them).
- Checked with the signed in paid account, about 20 small prompts, mostly Claude Haiku: `Test`, model list, limits, a tool call, resume, structured output (Claude, and GPT with the strict rewrite), effort and model change, lockdown as reported by the model (only `liveai-*` tools, no web search), steering, interrupt, compaction, context, fork, rewind, a search of the application's own, delete. The sign-in was not changed and the sessions were deleted.

Decisions where the plan was silent or wrong:
- The SDK's `fetchManagedSettings` is `enableManagedSettings` on the wire, and the session's `provider` option is now `inference` (used only to test against the fake model).
- An empty `COPILOT_HOME` is signed in through the GitHub CLI, not Copilot's own login, so the account list of the user's `config.json` is copied into the library's folder.
- Copilot records nothing of an interrupt that the model sees, and the next prompt made a hosted model finish the stopped request. The prompt after an aborted one carries a note.
- A capability is matched among Claude and GPT models where there are any: by the hints in names, "Strong" was Kimi K3.1 Pro.
- Workspace and user hooks, extra MCP servers and the coding sections stay out; `AGENTS.md` and `.github/copilot-instructions.md` are read.
- Not called experimental: the paid plan checks the plan names are done.

Gaps:
- Not tried against the real account: a GitHub token as the key, `auto`-only plans (Free, Student), quota and rate limit errors and the retry and model change events as GitHub sends them, images and attachments, a kept session over a long conversation. Failures are tested with a model of the test's own only.
- The `Scope` and names of quota windows other than premium requests are guesses; the account reported one window with a limit.
- An interrupted model call reports no usage. When the library has to end a process that ignored an interrupt, the next prompt has no note of it.
- Sign-in where the token is in `config.json` (no keychain), macOS and Windows were not tried.
- The library's folder `~/.copilot/liveai` now exists on this machine (it holds a copy of the account list, no sessions).
