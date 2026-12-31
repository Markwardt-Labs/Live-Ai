# Findings from T3 Code

A comparison of [T3 Code](https://github.com/pingdotgg/t3code) with this library, and what could be worth taking from it. These are findings and suggestions, not a plan, and nothing here is implemented. What is scheduled is in `Plan.md`, which may differ in the details: the status column shows which items it covers.

**How it was done:** T3 Code was read at commits `56dffb43` , `bb2a0d17` and `b74a6d49` (all 2026-12-30), not run. Statements about Live-Ai were checked against its code. Statements about how the AI tools behave come from T3 Code's source, so items marked **Verify** need a check against the real tool first. Items marked **Tested** were tried with Claude Code 2.1.358 against a fake model and a fake tool server. T3 Code is MIT licensed, so its approach can be reused; code copied from it would need its notice in `THIRD-PARTY-NOTICES.txt`.

**What T3 Code is:** a TypeScript application (server, web, desktop, mobile) for running coding agents. It drives many of the same tools, but keeps their native tools on and puts an application around them. Live-Ai is a library that supplies its own tools. So the parts worth taking are how it handles the tools' protocols and long-running sessions, not its product features.

**Sizes:** S is one area and a few files, M is several areas or a new public type, L is a new subsystem.

## Summary

| # | Item | Kind | Size | Priority | Status |
|---|---|---|---|---|---|
| 1 | Shell output keeps the end, not only the start | Fix | S | 1 | Planned |
| 2 | Interrupt that cannot hang | Fix | S | 1 | Planned |
| 3 | Claude's thinking summaries | Fix | S | 1 | Planned |
| 4 | Typed failures | Improve | M | 1 | Planned |
| 5 | Retries and model changes made visible | Improve | M | 1 | Planned |
| 6 | Tool version check | Improve | S | 2 | Planned |
| 7 | Recorded transcripts in tests | Improve | M | 2 | Planned |
| 8 | Questions with choices | Improve | S | 2 | Planned |
| 9 | Fuller usage numbers | Improve | S | 2 |  |
| 10 | "Session in use" detection | Improve | S | 2 |  |
| 11 | Approval hook for tool calls | New | M | 2 | Rejected |
| 12 | Continue after a usage limit | New | S | 2 |  |
| 13 | Better `delegate` | New | M | 2 | Planned as helper choices |
| 14 | File checkpoints for `Rewind` | New | L | 3 |  |
| 15 | Move a session to another provider | New | L | 3 | Planned |
| 16 | Automatic compaction | New | M | 3 |  |
| 17 | Several accounts per provider | New | M | 3 |  |
| 18 | Smaller additions | New | S each | 3 |  |
| 19 | Claude ends a silent tool call after 5 minutes | Fix | S | 1 | Planned |
| 20 | An interrupt leaves the running tool working | Fix | S | 1 | Planned |
| 21 | Steered input that Codex refuses is lost | Fix | S | 1 | Planned |
| 22 | Tokens of a failed prompt are not counted | Fix | S | 2 | Planned |
| 23 | Codex's limits are not reported during a prompt | Fix | S | 2 | Planned |
| 24 | Background tasks that end or are stopped unseen | New | M | 2 | Planned |
| 25 | The AI goes on after the application is killed | Fix | M | 2 | Planned |
| 26 | Codex 0.180.0 breaks Codex support | Fix | S | 1 | Planned |
| 27 | Input that an interrupt overtakes is lost | Fix | S | 1 | Planned |
| 28 | The AI is not told why its work stopped | Improve | S | 2 | Planned |
| 29 | Shared tests against the real programs | Improve | M | 1 | Planned |

## Better ways to do what Live-Ai already does

### 1. Shell output keeps the end, not only the start

- **Today:** `ShellOutput` keeps the first 64 KB and drops every later line. The end of a long build or test run, where the errors and totals are, is lost. For a background command, `task_output` shows the same old lines forever once the limit is reached, so the AI cannot see progress.
- **Change:** keep a head (about 16 KB) and a rolling tail (about 48 KB), with a line between them saying how much was left out. `Tail` reads from the rolling part. Also cap a single line, since one huge line currently passes the limit.
- **Later:** a `PromptToolOutputEvent` with output as it arrives, so an application can show a running command. T3 Code streams command output to its interface.

### 2. Interrupt that cannot hang

- **T3 Code:** waits 10 seconds for the tool to confirm a stop, then falls back to ending the process (`ClaudeAdapter.ts`, `CodexAdapter.ts`: `*_STOP_CONFIRM_TIMEOUT_MS`).
- **Today:** `PromptSession.Interrupt` writes the request to a running process and returns `true`. If the tool ignores it, the turn stays open until the caller cancels the prompt.
- **Change:** if the turn has not ended within a deadline (10 seconds, timed with `TimeProvider`), cancel the turn's own token, which ends the process. The next prompt resumes the conversation in a new process, as it already does after a crash.
- **Risk:** the partial turn may be missing from the stored conversation after a kill. The documentation should say so.

### 3. Claude's thinking summaries

**Since checked:** the flag works, as `Plan.md` records. Longer notes to the user also arrive as thinking on current models, so the plan tells the two apart.

- **T3 Code:** starts Claude with `--thinking-display summarized` and the setting `showThinkingSummaries: true`, and receives thinking as text.
- **Today:** Live-Ai raises a notice saying that the tool "does not report what it thinks". `ClaudeEngine.Reasoning` already turns `thinking_delta` text into `PromptThinkingEvent`, so only the request for it seems to be missing.
- **Change:** pass the flag and setting. Raise the notice only when a thinking block ends without any text.
- **Known risk:** `Docs/Components/Engines.md` records that thinking text is usually empty in this mode, and reports that `showThinkingSummaries` does not change that. The flag may be what is missing, but that is not shown.
- **Verify:** both names are present in the installed Claude Code 2.1.358, but the flag is not in its `--help`. Check that it works in print mode, for every model tier, and that older versions do not refuse to start because of it (see item 6).

### 4. Typed failures

- **T3 Code:** every failure has a class (`usage_limit`, `provider_error`, `transport_error`, `permission_error`, `validation_error`, `unknown`), a code, whether a retry can help, and when a limit resets (`packages/contracts/src/orchestrationV2.ts`).
- **Today:** `PromptSessionException` and `PromptFailureEvent` carry a message. An application must search English text to tell "sign in again" from "try again in an hour".
- **Change:**

```csharp
public enum PromptFailureKind { Unknown, UsageLimit, Authentication, Overloaded, Connection, ContextFull, Refused, InvalidRequest, SessionInUse, ToolMissing }

public sealed record PromptFailure
{
    public required PromptFailureKind Kind { get; init; }
    public required string Message { get; init; }
    public string? Code { get; init; }
    public bool? IsRetryable { get; init; }
    public DateTimeOffset? ResetsAt { get; init; }
}
```

  `PromptSessionException.Failure` and `PromptFailureEvent.Failure` expose it. Each engine maps its own signals:

  - Claude: `terminal_reason`, `api_error_status`, and the last rejected `rate_limit_event` for the reset time.
  - Codex: `codexErrorInfo` on the turn's error.
  - OpenCode: the error's name and status code.
  - Local models: the HTTP status.

- **Rule:** map only structured fields. Anything unrecognised is `Unknown` with the original message, never a guess from its wording.
- **Verify:** record one real example of each reachable failure (see item 7).
- **Needed by:** items 5, 10, 12 and 15.

### 5. Retries and model changes made visible

- **T3 Code:** shows each retry with its attempt number and delay, and gives up after a 10 minute budget (`packages/provider-core/src/server/failure.ts`). It also reports when a provider answers with a different model than the one asked for.
- **Today:**
  - Claude's `api_retry` and Codex's `error` with `willRetry` are ignored, so a long retry looks like a hang.
  - Claude's `model_refusal_fallback` and Codex's `model/rerouted` are ignored, so the caller is not told that another model answered.
  - OpenCode's first scheduled retry is treated as the failure of the turn, so one brief overload ends it. No retry on the library's side was found that would make up for that.
- **Change:** add `PromptRetryEvent` (attempt, most attempts, delay, `PromptFailure`) and `PromptModelChangedEvent` (from, to, reason). Let OpenCode retry failures that are retryable within a budget; still fail at once on usage limits and authentication.
- **Since checked:** `Plan.md` lists the shapes. Only Claude's `api_retry` was seen in a real run so far.

### 6. Tool version check

- **T3 Code:** keeps supported version ranges and known models per tool in a data file (`ModelManifest.ts`, `model-manifest.json`), and tells the user when a tool is too old.
- **Today:** Live-Ai never reads the tool's version. An old tool fails with whatever error an unknown flag gives.
- **Change:** read `--version` once per command and environment. `Test` reports the version found, the lowest one supported and the highest one tested. Below the minimum is an error; above the tested one is only information. Flags that need a newer version are left out for older ones.
- **Skip:** downloading the manifest while running. A library should not call home; ship the data with each release.

### 7. Recorded transcripts in tests

- **T3 Code:** replays recorded sessions of the real tools through its adapters (`apps/server/replays`).
- **Today:** the tests use hand-written stand-ins. They prove that Live-Ai handles what we believe the tools send, not what they do send.
- **Change:**
  1. A script in `Scripts/` that runs a fixed set of prompts against the installed tools and stores the lines in `Tests/`, with ids, paths and account details removed. It is run by hand because it uses a real account.
  2. Tests that feed each recording to its engine and compare the resulting events.
  3. An optional protocol trace at `Trace` level that logs message types and sizes, never contents, as T3 Code does in `nativeProtocolLogging.ts`.
- **Order:** do step 1 before items 4 and 5. It answers most of the **Verify** points.

### 8. Questions with choices

- **T3 Code:** a question has a header, options, multiple choice, and whether a free answer is allowed (`providerRuntime.ts`, `UserInputQuestion`).
- **Today:** `PromptAsker` takes one string and returns one string, so an application cannot offer buttons.
- **Change:** pass a `PromptQuestion` record (`Text`, `Header`, `Options` with label and description, `AllowsMultiple`, `AllowsOther`) and return the chosen labels or free text. The library checks the answer against the options. This replaces the old signature.

### 9. Fuller usage numbers

**Cost is not wanted:** the plan removes cost tracking, so only the token counts and the compaction point here still apply.

- **T3 Code:** tracks reasoning tokens, when the prompt cache expires, and the point of automatic compaction, and prices usage from a public rate table.
- **Today:** Claude's cache writes are added to `InputTokens` although they are priced differently, reasoning tokens are not reported, and Codex has no cost.
- **Change:** add `CacheWriteTokens` and `ReasoningTokens` to `PromptUsage`, and `CompactsAt` to `PromptContext` where the tool reports it. Leave Codex's cost empty: a built-in price table goes out of date and would show wrong amounts. An application can calculate it from complete token counts.

### 10. "Session in use" detection

- **T3 Code:** recognises Codex's "already has an active writer" error and reports that the conversation is open elsewhere. For that it shares Codex's `thread-writer-locks` folder between its private state folders.
- **Verify:** Live-Ai's private Codex folder (`CodexHome`) does not link that folder, so the error probably never appears between Live-Ai and the user's own Codex. Linking it comes first.
- **Today:** two loads of one session do not share a gate. Avoiding that is documented as the caller's responsibility.
- **Change:** add `PromptFailureKind.SessionInUse`, which the plan leaves out, and map the Codex error to it. Then consider a lock file, held open while a session is loaded, in the session's data folder. It covers every provider and is released by the system after a crash. It only works for disk stores, so other stores keep today's rule.

### 19. Claude ends a silent tool call after 5 minutes

- **T3 Code:** gives its tool server a `timeout` of 65 minutes in Claude's configuration (`ClaudeAdapter.ts`, `CLAUDE_T3_MCP_TOOL_TIMEOUT_MS`).
- **Today:** Live-Ai sets only `MCP_TOOL_TIMEOUT`. Claude Code also has an idle limit of 5 minutes for a tool server reached over HTTP, and Live-Ai's server sends nothing until a tool is done. So a long `shell`, `delegate`, `task_wait` or `ask_user` fails for the AI while its work goes on.
- **Tested:** a call of 330 seconds was ended after exactly 300, and finished with the `timeout` set.
- **Change:** write `timeout` into the server's entry in `ClaudeEngine.Remote`.

### 20. An interrupt leaves the running tool working

- **T3 Code:** a cancelled call reaches the tool's handler, and a stop also ends the helpers.
- **Today:** `Interrupt` stops background tasks and the AI, but a tool that is running is only given the token of the whole tool server. A command can go on changing files for up to an hour, and a helper goes on using tokens.
- **Tested:** Claude Code sends `notifications/cancelled` with the id of the call at once. `PromptToolServer` answers it and does nothing.
- **Change:** a token for each call, cancelled by that message, by an interrupt and by the end of the prompt.

### 21. Steered input that Codex refuses is lost

- **T3 Code:** waits for the answer to `turn/steer`, and counts the input as delivered only when Codex has recorded it.
- **Today:** `CodexProcess.Steer` returns `true` once the request is written, and the answer is dropped unread. If the turn had just ended, the user's message disappears without an error.
- **Change:** wait for the answer, and queue the input again when it was refused.
- **Verify:** whether OpenCode can lose input in the same way.

### 22. Tokens of a failed prompt are not counted

- **T3 Code:** keeps what was used up to the failure.
- **Today:** no engine reports usage for a failed prompt, so `Usage` is too low. A failed helper's tokens are lost as well, which the plan covers.
- **Change:** report usage before the failure, for every provider.

### 23. Codex's limits are not reported during a prompt

- **T3 Code:** reads `account/rateLimits/updated`, which can hold only part of the values, and merges it into what it knows.
- **Today:** only Claude raises `PromptWindowsEvent` while it works.
- **Change:** do the same for Codex. Typed failures need it too, as Codex's reset time is only there.

### 26. Codex 0.180.0 breaks Codex support

Found while updating the installed tool, not taken from T3 Code. No session starts, history is empty and deleting a session breaks its forks. `Plan.md` has the details.

### 27. Input that an interrupt overtakes is lost

- **T3 Code:** counts steered input as delivered only when the provider has recorded it, and queues it again otherwise (`CodexSteerReceipts.ts`, `requeueUnreadSteers` in `Orchestrator.ts`).
- **Today:** when `Send` adds input to running work and `Interrupt` follows before the AI has read it, the input is gone, although it was accepted. The same can happen when the turn fails.
- **Tested:** Codex 0.147.0 and 0.180.0 accept the input and drop it. Claude Code 2.1.358 would start a new turn with it, but `ClaudeProcess` ends the process at that point.
- **Change:** keep input until the provider has recorded it (Codex reports it with the `clientUserMessageId` it was given, Claude Code repeats it), and send what was not read along with the next prompt.
- **Verify:** what OpenCode does.

### 28. The AI is not told why its work stopped

- **T3 Code:** tells the AI in its next turn when background work was lost because the server restarted, and when a turn was stopped by an error and not by the user (`RestartBackgroundNote.ts`).
- **Today:** background tasks end when a session is closed, and a loaded session's AI still believes that they run. The plan's note covers only an interrupt. Claude Code also records every interrupt as "[Request interrupted by user]", which will be wrong when the library ends a turn itself, such as after the retry budget.
- **Change:** store the running tasks with the session and name them in a note after `Load`. Add a note when the library ended the turn.

### 29. Shared tests against the real programs

- **T3 Code:** has one contract that every adapter must pass, and replays recordings of the real tools.
- **Today:** the stand-in scripts accept any setting, so every test passed while Codex 0.180.0 refused to start.
- **Change:** run the plan's shared test suite also against the installed programs with a fake model on this computer. It needs no account and costs nothing, and can be run after each update of a tool. The plan has this for Copilot only.
- **Tested:** all three programs work this way. It showed the cut tool results, the lost input and the difference between the two kinds of 429.

## New features that suit a library

### 11. Approval hook for tool calls

**Rejected:** approving single tool calls is too fine-grained a control to be useful.

### 12. Continue after a usage limit

- **T3 Code:** can resume a thread by itself when its limit resets, and refuses if the reset time had already passed when the failure came in, which prevents a retry loop (`usageLimitRecovery.ts`).
- **Change:** a small opt-in helper that waits until `ResetsAt` plus a margin and prompts again, at most once per reset time. Do not make it the default: a prompt that silently waits for hours is a surprise.
- **Needs:** item 4.

### 13. Better `delegate`

**Planned differently:** named helper choices with any provider replace step 1. Steps 2 and 3 are not planned.

- **T3 Code:** lets an agent start other threads with a chosen provider and model, message them again, and give them their own git worktree.
- **Today:** a helper gets a task, optional shared context and a background flag. It always uses the same model and cannot be asked a second question.
- **Change, in this order:**
  1. A general capability and effort for the helper, using the existing general model targets, limited by what the application allows. A cheap model for searches is the main gain.
  2. A follow-up message to a finished helper.
  3. A separate git worktree for a helper that writes, so that helpers do not overwrite each other. The AI merges the result itself. Only for git workspaces.

### 14. File checkpoints for `Rewind`

- **T3 Code:** records the workspace after each turn using a temporary git index and hidden refs, so the user's index, branch and history are untouched (`CheckpointStore.ts`, `GitVcsDriver.ts`). It refuses to restore when that could destroy someone else's changes (`CheckpointRestoreSafety.ts`).
- **Today:** `Rewind` and `Fork` change the conversation only. The files keep changes that the AI no longer knows it made.
- **Change:** opt-in per session. `IPromptCheckpoints` with `Capture`, `Diff` and `Restore`, and a `Rewind` option to restore files as well. Start with git workspaces.
- **Rules:** store the refs under a Live-Ai name, delete them with the session, never touch ignored files, take a checkpoint before restoring so that it can be undone, and refuse while another loaded session uses the folder.
- **Risk:** the highest of any item here, as a mistake loses user files. It needs its own design before any code. Submodules, large untracked files and nested repositories are the hard cases.

### 15. Move a session to another provider

**Planned differently:** the session switches in place and keeps its identifier, instead of forking.

- **T3 Code:** starts the new provider with a bounded summary of the old conversation. The budget is 16,000 tokens and favours the first and latest instructions, the latest reply, outcomes and file changes. What was left out is listed (`ContextHandoffService.ts`, `handoffBudget.ts`).
- **Today:** a session belongs to one provider for its whole life.
- **Change:** `IPromptSession.Fork` with another setup. The new session's first prompt carries the history within a budget, marked as history rather than as instructions. The full history goes into the new session's `.liveai-session` folder so that the AI can look up what was left out.
- **With item 4:** this lets an application move on to another provider when one reaches its limit.

### 16. Automatic compaction

- **T3 Code:** compacts an idle session about two minutes before its prompt cache expires, while reading it is still cheap, and only for large contexts (`IdleCompaction.ts`). It can also prepare a compaction in the background as the context fills (`BackgroundCompaction.ts`).
- **Today:** `Compact` is called by hand, or the tool compacts at its own limit in the middle of work.
- **Change:** an opt-in policy on the session that compacts between turns above a chosen share of the context. Add the cache-aware version only if usage numbers show a benefit. Skip background compaction, which is complex and depends on provider details.

### 17. Several accounts per provider

- **T3 Code:** allows several instances of one provider, each with its own configuration folder and environment, for example a work and a private account or a router with a compatible API.
- **Today:** the command and configuration folder belong to the environment, not to the setup.
- **Change:** optional configuration folder, base URL and environment variables on the setup. Secret values must be left out of printed output, as the API key already is.
- **Check first:** two environments in one application may already cover this. If so, documenting that is enough.

### 18. Smaller additions

- **Stateless request:** one call that returns text or a typed answer without a stored session, for titles and summaries.
- **Session title and created time:** in `PromptSessionInfo`, plus a small set of values the application can store itself.
- **Plan tool:** a library `update_plan` tool with a `PromptPlanEvent`, the same for all providers, so an application can show progress.
- **Skills:** a library tool that lists and reads `SKILL.md` folders chosen by the application. The tools' own skill support is switched off today.
- **Extra writable folders:** a write version of `GrantReadAccess`.

### 24. Background tasks that end or are stopped unseen

- **T3 Code:** starts a new turn with the result when a background task ends after the reply, and tells the AI in its next turn what a stop ended.
- **Today:** the AI is told to wait for every task before it replies. When it does not, nobody hears that the task ended. After an interrupt, the AI does not know which tasks were stopped.
- **Change:** a `PromptTaskEvent` when a task ends, a note about stopped tasks with the next prompt, and as an opt-in a new turn with the result.

### 25. The AI goes on after the application is killed

- **T3 Code:** a small watcher ends the AI's processes when the application's end of a pipe closes.
- **Today:** a normal exit ends the processes. After a crash or a kill nothing does: the Perl process between them only passes signals on.
- **Tested:** Claude Code alone went on sending requests to the model for at least 25 seconds after its host was killed, 12 in all, until it was ended by hand. In Live-Ai its tools would be gone by then, so it would mostly waste tokens.
- **Change:** let the Perl process also notice that the application is gone. Windows needs a job object.

## Maybe later

- **ACP as a generic provider:** would add many agents at once, but gives up steering, forking at a point and the guarantee that only library tools are used. Worth it only as a clearly limited provider, if someone needs one of those agents.
- **Releasing idle processes:** T3 Code ends idle sessions after 2 minutes, or 30 when they cannot be resumed. Live-Ai keeps them on purpose. An opt-in idle time would help applications with many open sessions.
- **`respond` in place of `--json-schema` for Claude:** the schema is fixed when the process starts, so changing it costs a restart. The existing `respond` tool could avoid that, but the AI may forget to call it. Measure before deciding.
- **Prompt suggestions, goals, importing the tools' own sessions:** provider-specific, with little use for a library so far.

## Leave out

These belong to an application built on the library: user interface, remote access, mobile, terminals, browser and device previews, pull requests and issue trackers, scheduled tasks, voice, telemetry, and installing the tools.

## Keep as it is

Live-Ai already matches or goes beyond T3 Code here, so the comparison is no reason to change these:

- One set of confined tools for every provider, instead of each tool's own.
- Steering, notes, forking and rewinding to a point.
- General model and effort targets.
- Subscription windows with their scope.
- Tiered session storage, background tasks and process isolation.

## Suggested order for the rest, if taken up

1. **After typed failures:** 10, then 12.
2. **Small additions:** 9, and what is left of 13 one step at a time.
3. **Larger features:** 14, 16 and 17, each with its own design, and 18 when needed.

## Open questions

| Question | Recommendation |
|---|---|
| Should file checkpoints support folders without git? | Not at first |
| Should idle processes be released? | Only as an opt-in, and only if needed |
