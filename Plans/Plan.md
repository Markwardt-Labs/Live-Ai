# Plan

The work to implement, in this order. All of it is implemented; `Progress.md` records the decisions made and what is still unverified. Items 1 and 2 fix faults in what exists, and come first. Items 11, 15 and 16 break callers. Items 5, 12, 17 and 18 add members to public interfaces, which breaks anything that implements them. All belong before the first release.

**One API that acts the same.** The goal of the library is a uniform API: each provider does things in the best way it can underneath, and a caller does not need to know how. A caller decides what a session may do, such as search the web, not how a provider does it. The library fills a gap itself, and there is no list of what each provider can do. What a subscription or API key allows, such as which models and efforts are valid, limits every provider in the same way. The one accepted exception is PDF attachments, which only Claude takes.

**Every item** that changes public behaviour also updates the fakes in `Testing/` (`FakePrompter`, `FakePromptSession`) and the relevant file in `Docs/`, and ends with the repository's verification steps.

## 1. Codex 0.180.0

Codex support does not work with 0.180.0. **Checked** by running a Live-Ai session against a fake model, on 0.180.0 and on 0.147.0, where all of it works.

- **No session starts, the setting:** 0.180.0 refuses the unknown `-c tools.view_image=false`. Remove it; `features.view_image=false` is already passed.
- **No session starts, the path:** `-c projects."<path>".trust_level=...` is split at every dot, so it is refused for any workspace path with a dot in it. Write it as `projects={"<path>"={trust_level="untrusted"}}`.
- **History and forks:** new conversations use a paginated format. `GetHistory` returns nothing from it, so there is no point to rewind to, and a fork refers to its original, so deleting the original session breaks the fork. Start threads with `historyMode: "legacy"`, which needs `experimentalApi` in `initialize`. **Checked:** history is recorded as before, and a fork still works after its original is deleted.
- **Risk:** the option is experimental and may go away. Reading the new format (`item_completed` records with `UserMessage`, `AgentMessage` and `McpToolCall` items) and copying a fork's history is the work that would then be needed.
- **Checked** on both versions: rewinding and forking at a point work with this format, also for a conversation made on 0.147.0 and opened on 0.180.0. The trust setting takes effect, even when the user's own settings trust the folder. With the library's rewritten model catalog, a model Codex knows is offered only the library's tools and the three MCP resource tools.
- **Older versions:** 0.147.0 accepts all three changes.

## 2. Six faults in what exists

- **Long tool calls fail on Claude.** Claude Code ends a call to an HTTP tool server after 5 silent minutes, whatever `MCP_TOOL_TIMEOUT` says, while the tool goes on working. Write `timeout` (3,700,000 ms) into the server's entry in `ClaudeEngine.Remote`. **Checked** on 2.1.358: a call of 330 seconds was ended after 300, and finished with the setting.
- **An interrupt leaves the running tool working.** A tool's handler only gets the token of the whole tool server, so a command goes on changing files and a helper goes on using tokens. Give each call its own token, cancelled by `notifications/cancelled` (**checked:** Claude Code sends it at once), by `Interrupt` and by the end of the prompt. A cancelled call is answered as a tool error. Background tasks keep their own tokens, which `Interrupt` already cancels.
- **Steered input that Codex refuses is lost.** `CodexProcess.Steer` returns `true` once `turn/steer` is written, and the answer is dropped unread. Wait for the answer, and queue the input again, with its notes, when it was refused. **Verify:** whether OpenCode can lose input in the same way, and if so fix it too.
- **Input that an interrupt or a failure overtakes is lost.** Input that `Send` adds to running work is gone when the turn is interrupted or fails before the AI has read it. **Checked:** Codex 0.147.0 and 0.180.0 accept it and drop it, and Claude Code 2.1.358 would start a new turn with it, but `ClaudeProcess` ends the process at that point. Keep the input until the provider has recorded it (Codex reports it with the `clientUserMessageId` that it was given, Claude Code repeats it), and otherwise queue it again, with its notes. Like any input that waits, it then runs as the next work, also after an interrupt. **Verify:** what OpenCode does.
- **Tokens of a failed prompt are not counted.** No engine reports usage before a failure, so `Usage` is too low. Report what was used before the failure or interrupt is passed on, for every provider.
- **Codex's limits are not reported during a prompt.** Only Claude raises `PromptWindowsEvent`. Read `account/rateLimits/updated`, which can hold only some of the values, merge it into the latest known limits and raise the event.

## 3. One definition per provider

- **Today:** `Prompter` asks which kind of setup it has in `Check`, `Preferred`, `WithKey`, `ApiKey`, `CreateEngine` and `EngineKey`. A provider left out of `Preferred` or `WithKey` is silently ignored, and one left out of the others fails only when run.
- **Change:** one internal class per provider that answers all of it, with a single switch from setup type to class:

```csharp
internal interface IProviderDefinition
{
    PromptSetup Keyed { get; }
    PromptCapabilityModels? PreferredModels { get; }
    string? ApiKey { get; }
    string EngineKey { get; }

    void Check();
    IPromptEngine CreateEngine();
}
```

- **Not covered:** the `JsonDerivedType` attributes, `PromptProvider`, the settings on `PromptEnvironment` and the ranking in `PromptModelCatalog` still list providers.
- **Done when:** behavior is unchanged and the existing tests pass.

## 4. One test suite for every provider

- **Today:** almost every test is written for one provider, so two of them can behave differently with every test passing. Only `ConfigurationAcrossToolsTests` runs the same test for all.
- **Change:** extend that approach to one set of tests in `Tests/src/Integration/`, run once per provider against its stand-in: resume, interrupt, steering, fork, rewind, history, delete, structured output, a crash in the middle of a prompt, and nothing left running or waiting however a prompt ends.
- **Against the real programs:** the same suite also runs against the installed tools, with a fake model on this computer. It needs no account and costs nothing. It is opt-in, and is run after each update of a tool. A stand-in accepts any setting, which is how every test passed while Codex 0.180.0 refused to start.
- **Tool lockdown:** against a stand-in the suite checks what each provider is started with. Against the real program it checks which tools the model is given.
- **A new provider** is not done until it passes the whole suite.
- **Later items** add their behaviour to the suite.

## 5. Helpers with their own provider, model and effort

- **Today:** `delegate` takes a task, shared context and a background flag. A helper always uses the session's provider and model.
- **Change:** the application gives the session a list of named helper choices, and `delegate` takes the name of one.

```csharp
session.Configuration.Helpers =
[
    new() { Name = "searcher", Description = "Finding things in files", Setup = new CodexSetup(), Model = ..., Effort = ... },
    new() { Name = "reviewer", Description = "Checking finished work", Setup = new ClaudeSetup(), Model = ..., Effort = ... }
];
```

`Model` and `Effort` are the existing `PromptModelTarget` and `PromptEffortTarget`, so a choice can be general or named.

- **The AI** sees only the names and descriptions, never setups or keys.
- **The user** controls the choices through the application, which shows the list and leaves out what is switched off. The list is the only limit: a choice may be stronger than the session's own model.
- **Setting:** one setting on the session says what `delegate` may do, stored like the others:
  - `Open` (default): a named choice, or no name for the session's own provider and model.
  - `ChoicesOnly`: only a named choice. With an empty list there is no `delegate` tool.
  - `Off`: there is no `delegate` tool.
- **A changed list** applies from the next prompt, ending a kept process if needed, since the tool's description names the choices.
- **Stored** with the session, like its setup, so printed output must hide the keys in these setups too. Forks keep the list. A setup's workspace path is ignored, and a missing API key is filled from the environment as usual.
- **Inside the library:** a session is tied to one provider's engine and cannot reach another's. Item 3's definitions, through the prompter so that the provider's engine is shared, are what a session uses to create such a helper.
- **Permissions:** helpers get the same Live-Ai tools as the session, and cannot delegate further, so another provider does not widen access.
- **Shared context** works only within one provider until item 17. Until then `delegate` refuses it for a choice of another provider.
- **Usage:** helpers' tokens are added to the session's, also when a helper fails. Today a failed helper's tokens are lost.
- **Data:** a helper of another provider sends the project's content to that company. The documentation should say so.

## 6. Shell output keeps the end, not only the start

- **Today:** `ShellOutput` keeps the first 64 KB and drops every later line. The end of a long build or test run, where the errors and totals are, is lost. For a background command, `task_output` shows the same old lines forever once the limit is reached, so the AI cannot see progress.
- **Change:** keep a head (about 16 KB) and a rolling tail (about 48 KB), with a line between them saying how much was left out. `Tail` reads from the rolling part. Also cap a single line, since one huge line currently passes the limit.
- **Progress bars:** a carriage return alone counts as the end of a line today, so every redraw would become a line and fill the tail. Only the last state of a redrawn line is kept.
- **What the AI is shown:** every provider cuts a long tool result again, each in its own way and without the library knowing. The library alone decides how long a result may be, so the provider's limit is raised above that, also for the application's own tools. Long files and `fetch_url` gain from it too. **Checked** with 65,000 to 73,500 characters, which arrived whole with the setting:

  | Provider | Cuts at about | What is left | Setting |
  |---|---|---|---|
  | Claude 2.1.358 | 50,000 characters | a 2 KB preview, and a file that a confined session cannot read | `_meta["anthropic/maxResultSizeChars"]` for each tool in `tools/list` |
  | Codex 0.147.0 and 0.180.0 | 48,000 characters (10,000 tokens) | start and end, without the middle | `tool_output_token_limit` |
  | OpenCode 2.2.5 | 50 KB | the start, and a file as with Claude | `tool_output` with `max_lines` and `max_bytes` |

- **Not in this plan:** a `PromptToolOutputEvent` with output as it arrives, so an application can show a running command.

## 7. Interrupt that cannot hang

- **Today:** `PromptSession.Interrupt` writes the request to a running process and returns `true`. If the tool ignores it, the turn stays open until the caller cancels the prompt.
- **Change:** if the turn has not ended within a deadline (10 seconds, timed with `TimeProvider`), cancel the turn's own token, which ends the process. The next prompt resumes the conversation in a new process, as it already does after a crash.
- **Also covered:** Codex and OpenCode ignore an interrupt that arrives while the conversation is still being opened, although `Interrupt` returns `true`. `Compact` cannot be interrupted at all today: `Interrupt` returns `false`. It gets the same behaviour as a prompt.
- **Risk:** the partial turn may be missing from the stored conversation after a kill. The documentation should say so.

## 8. Recorded transcripts and version checks

- **Today:** the tests use hand-written stand-ins. They prove that Live-Ai handles what we believe the tools send, not what they do send.
- **Change:**
  1. A script in `Scripts/` that runs a fixed set of prompts against the installed tools and stores the lines in `Tests/`, with ids, paths and account details removed. It is run by hand because it uses a real account.
  2. Tests that feed each recording to its engine and compare the resulting events. A recording holds both directions, so it also shows whether Live-Ai sends what the tool expects.
  3. An optional protocol trace at `Trace` level that logs message types and sizes, never contents.
- **Order:** do step 1 before items 9 and 10. It answers most of their **Verify** points.
- **Versions today:** Live-Ai never reads a tool's version. An old tool fails with whatever error an unknown flag gives.
- **Versions change:** read `--version` once per command and environment. `Test` reports the version found, the lowest one supported and the highest one tested. Below the minimum, or one known not to work, is an error; above the tested one is only information. Flags that need a newer version are left out for older ones.
- Version data ships with each release and is not downloaded while running.

## 9. Typed failures

- **Today:** `PromptSessionException` and `PromptFailureEvent` carry a message. An application must search English text to tell "sign in again" from "try again in an hour".
- **Change:**

```csharp
public enum PromptFailureKind { Unknown, UsageLimit, RateLimit, Authentication, Overloaded, Connection, ContextFull, Refused, InvalidRequest, ToolMissing }

public sealed record PromptFailure
{
    public required PromptFailureKind Kind { get; init; }
    public required string Message { get; init; }
    public string? Code { get; init; }
    public bool? IsRetryable { get; init; }
    public DateTimeOffset? ResetsAt { get; init; }
}
```

  `PromptSessionException.Failure`, `PromptFailureEvent.Failure` and `PromptTestResult.Failure` expose it, the last so that an application can tell a missing tool from a missing sign-in. Each engine maps its own signals:

  | Kind | Claude | Codex | OpenCode |
  |---|---|---|---|
  | Where it is | `api_error_status`, then `terminal_reason` | `codexErrorInfo`: a name, or an object with the name as its only key | the error's `type`, then its `status` |
  | `UsageLimit` | 429 after a rejected `rate_limit_event` | `usageLimitExceeded` | `provider.quota` except with 402 (an empty balance, which never resets) |
  | `RateLimit` | any other 429 | `rateLimitExceeded`, `responseTooManyFailedAttempts` with 429 | `provider.rate-limit` |
  | Reset time | the last rejected `rate_limit_event` | not in the error, so from the latest limits (item 2) | `error.resets_at` in the response body |
  | `Overloaded` | 529 | `serverOverloaded` | |
  | `Authentication` | 401 | | |
  | `ContextFull` | `prompt_too_long` | | |
  | `Connection` | | `httpConnectionFailed`, `responseStreamConnectionFailed`, `responseStreamDisconnected`, each without a status | |

  `UsageLimit` means that the plan's allowance is used up until it resets. `RateLimit` means too many requests for the moment, which passes in seconds or minutes, so an application should not move to another provider because of it.

  Claude's 401 and both kinds of 429 are checked against 2.1.358. The rest comes from T3 Code's source, and the empty fields are open.

- **An error is not a message:** Claude Code sends an API error as an assistant message first (`is_api_error_message`, model `<synthetic>`), which Live-Ai reports as something the AI said. That message is left out, and only the failure is reported.
- **Failed compaction:** Claude Code reports it only in a status line (`compact_result: "failed"`, with `compact_error`), while the result says success. So `Compact` succeeds today although nothing was compacted. It becomes a failure.
- **Rule:** map only structured fields. Anything unrecognised is `Unknown` with the original message, never a guess from its wording.
- **Verify:** record one real example of each reachable failure (item 8).

## 10. Retries and model changes made visible

- **Today:**
  - Claude's `api_retry` and Codex's `error` with `willRetry` are ignored, so a long retry looks like a hang. Claude Code even retries a wrong API key 10 times, which took 3 minutes in a test.
  - Claude's `model_refusal_fallback` and Codex's `model/rerouted` are ignored, so the caller is not told that another model answered.
  - OpenCode's first scheduled retry is treated as the failure of the turn, so one brief overload ends it. No retry on the library's side was found that would make up for that.
- **Change:** add `PromptRetryEvent` (attempt, most attempts, delay, `PromptFailure`) and `PromptModelChangedEvent` (from, to, reason). Not every tool gives a count or a delay, so those can be missing. Let OpenCode retry failures that are retryable within a budget.
- **Fail at once** on a `UsageLimit` and a failed sign-in, for every provider: the first retry with such a cause ends the turn. A `RateLimit` is retried within the budget. **Checked:** Claude Code with an API key got past two such answers in 4 seconds, and with a used-up subscription it fails by itself without retrying.
- **Back to the chosen model:** after a refusal Claude Code stays on the other model, while `ClaudeProcess` believes that the chosen one is still set and never sets it again. The next prompt sets it.
- **Budget:** a turn fails after 10 minutes of retrying, timed with `TimeProvider`, for every provider. For Claude, the 10 minutes count silence since the latest attempt, as one slow attempt can take minutes. A turn over its budget is ended as in item 7.
- **Shapes:** the first is checked. The others come from T3 Code's source and have to be recorded (item 8):

  | Message | Fields |
  |---|---|
  | Claude, `system` / `api_retry` | `attempt`, `max_retries`, `retry_delay_ms`, `error_status`, `error` |
  | Claude, `system` / `model_refusal_fallback` | `original_model`, `fallback_model`, `scope` (ignored when `local`) |
  | Claude, `system` / `informational` | `model_restriction` with `requested_model` and `effective_model`, a second way in which the model changes |
  | Codex, `error` | `willRetry`, `error`; no count and no delay |
  | Codex, `model/rerouted` | `fromModel`, `toModel`, `reason` |
  | OpenCode, `session.retry.scheduled` | `attempt`, `at`, `error`; no limit |

## 11. Questions with choices

- **Today:** `PromptAsker` takes one string and returns one string, so an application cannot offer buttons.
- **Change:** pass a `PromptQuestion` record (`Text`, `Header`, `Options` with label and description, `AllowsMultiple`, `AllowsOther`) and return the chosen labels or free text. The library checks the answer against the options. This replaces the old signature.

## 12. Web search that acts the same

- **Today:** Claude and Codex use their vendor's search, and local models use the library's `search_web`. Events name these `WebSearch`, `web_search` and `search_web`.
- **One name:** every search is reported as a `search_web` call, with the same `Server` value and an input of `{ "query": ... }`, whichever search ran. `GetHistory` does the same. Codex's history leaves searches out today.
- **Results:** a vendor's search reports what it reports. Codex gives only the query back, so the documentation says not to rely on the result of a search event.
- **A search service of the application's own** can be set on any session:

```csharp
public interface IPromptSearch
{
    Task<IReadOnlyList<PromptSearchResult>> Search(string query, CancellationToken cancellation = default);
}

session.Transient.Search = new MySearch(apiKey);
```

`PromptSearchResult` has a title, an address and a snippet.

- **With a service set,** every provider searches through it and its own search is switched off. The AI gets `search_web`, backed by the service.
- **Without one,** each provider uses the best search it has, as today.
- **`IsWebAllowed`** still decides whether the AI can search at all.
- **Transient,** like `Asker`: it is not stored, so it is set again after `Load`. It applies from the next prompt, ending a kept process if needed. Helpers use the session's service.
- **Failures** of the service go back to the AI as the tool's error.
- **Verify:** whether Codex already gives the query when a search starts. If not, the call is reported when the search ends.

## 13. Claude's thinking text

- **Today:** Claude's reasoning arrives empty, and Live-Ai raises a notice instead. The other providers report thinking.
- **Change:** start Claude Code with `--thinking-display summarized`, so that thinking arrives as `PromptThinkingEvent`. Raise the notice only when a thinking block ends without text.
- **Notes to the user:** current models write a longer note before a tool call, such as what they found and do next, as a thinking block as well ([Anthropic's description](https://platform.claude.com/docs/en/build-with-claude/thinking/progress-updates/reference)). Live-Ai reports these as thinking today, so an application misses something the AI told the user. They become a `PromptMessageEvent`, and appear in the history, which leaves them out.
- **Telling them apart:** with the flag, only the position does. As in T3 Code, a thinking block is a note when it has text, follows another thinking block of the same message and stands directly before a tool call. Its text is held back until the next block shows which it is. A note with no thinking before it stays thinking.
- **Checked** on Claude Code 2.1.358 with small real prompts: Haiku, Sonnet and Opus gave no reasoning text without the flag and a summary with it. The extra setting `showThinkingSummaries` was not needed. Sonnet wrote a note in the described position with and without the flag.
- **Still to check:** Fable, and the lowest Claude Code version that accepts the flag (item 8). Live-Ai leaves the flag out for versions below it.
- **Docs:** `Docs/Components/Engines.md` says the text is usually empty, which has to change.

## 14. Structured output that is always checked

- **Today:** Claude and Codex enforce the schema themselves. Local models are only asked for it in the prompt, since OpenCode's prompt API has no schema option. Codex refuses dictionaries and demands every optional property. An answer is checked only by reading it into the .NET type, and `respond` checks only that the top-level required properties are there.
- **Change:** the library checks every structured answer against the schema at every depth, for every provider, both final replies and `respond` answers.
- **A wrong answer** is sent back with what is wrong, and the AI is asked to correct only the answer, at most twice. After that it is a `PromptSessionOutputException`, as today. Claude Code giving up by itself (`structured_output_retry_exhausted`) counts as a wrong answer, not as a failed turn. A wrong `respond` answer is refused as the tool's error, as today, and the AI corrects it while it works.
- **Local models** also lose a code fence or text around the JSON before the check.
- **Codex:** a schema that it refuses, such as one with a dictionary, is asked for in the prompt like for local models. In the rewrite an optional property may also be `null`, and a `null` that the caller's schema does not allow is removed before the check, so leaving a value out works the same everywhere.
- **Validator:** the library's own, for the keywords its schemas use (`type`, `properties`, `required`, `items`, `enum`, `const`, `anyOf`, `$ref`, `additionalProperties`) and `oneOf`, `allOf` and `not`, so no new dependency. A `type` may be a list, and `additionalProperties` may be a schema.
- **Not checked:** other keywords, such as ranges, patterns and formats. A `$ref` that leads only back to itself is refused when the request is made, since checking it would never end.
- **Which schema:** the one the caller asked for, not the stricter rewrite that Codex is given.
- **Docs:** asking again adds to the history and to the token usage. `Docs/Api.md` says that a wrong answer is not retried and that Codex does not support dictionaries, and `Docs/Architecture.md` leaves the shape to the tools. All of that changes.
- **Limit:** a model that cannot follow a schema still fails, but it fails the same way on every provider.

## 15. No cost tracking

- **Today:** `PromptUsage.CostUsd` is filled by Claude, and by OpenCode for a model with a price. Codex gives none.
- **Change:** remove it, with the code that reads and sums it. Token counts and subscription limit windows stay.
- **Copilot** reports no cost either.

## 16. No inherited API keys

- **Today:** a tool inherits the application's environment. A session without an `ApiKey`, meant to use a subscription, can pick up a key the host happens to have and bill the API instead. An inherited `OPENCODE_PASSWORD` even breaks every local session, since it overrides the password that Live-Ai sets.
- **Change:** remove these variables from the environment a tool is started with. A key or address then reaches it only from the setup, from `PromptEnvironment`, or from the tool's own sign-in and settings.
- **Removed:**
  - Claude: `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_BASE_URL`, and the switches to another cloud (`CLAUDE_CODE_USE_BEDROCK`, `_VERTEX`, `_FOUNDRY`, `_MANTLE`, `_GATEWAY`, `_ANTHROPIC_AWS`, `_ANTHROPIC_GOOGLE_CLOUD`).
  - Claude, when the application itself was started from Claude Code: the variables of that session, such as `CLAUDECODE`, `CLAUDE_CODE_SESSION_ID`, `CLAUDE_CODE_MESSAGING_TOKEN` and `CLAUDE_EFFORT`. With them the new process acts as part of that session. T3 Code's `ClaudeHome.ts` has the list.
  - Codex: `CODEX_API_KEY`, `OPENAI_API_KEY`, and `OPENAI_BASE_URL` for older versions, as 0.147.0 no longer reads it.
  - Copilot: `COPILOT_GITHUB_TOKEN`, `GH_TOKEN`, `GITHUB_TOKEN`, the `COPILOT_PROVIDER_*` variables, `COPILOT_PROVIDERS_CONFIG`, `COPILOT_MODEL`, and `COPILOT_ASSISTED_APPROVAL`, with which it refuses to start.
  - Local models, through OpenCode: the hosted providers' key variables. `OPENCODE_PASSWORD` is set to the library's own password, next to `OPENCODE_SERVER_PASSWORD`.
- **Kept:** `CLAUDE_CODE_OAUTH_TOKEN`, which signs in to a subscription.
- **Claude's settings file:** a key in the `env` part of the user's `settings.json` beats the environment of the process, so it replaces the key of the setup. A session with an `ApiKey` is therefore also started with `CLAUDE_CODE_PROVIDER_MANAGED_BY_HOST=1`, with which Claude Code ignores such entries. Never without a key, as it also turns the subscription sign-in off. **Checked** on 2.1.358, all three.
- **Addresses:** add `BaseUrl` to `ClaudeSetup` and `CodexSetup`, and `ClaudeBaseUrl` and `CodexBaseUrl` to `PromptEnvironment` as the default for new sessions, so that a proxy or router can still be used. Codex takes it as its `openai_base_url` setting.
- **An address stays with its key:** it is copied into the session and stored like the key. `Load` uses the stored key with the current environment, so an address read from there could send the key to a different server.
- **Where:** every start of a tool, including `Test`, model listing, limit reading, branching and the call that reads Codex's built-in models. Each provider's definition (item 3) holds its list.
- **Side effect:** MCP servers that a tool starts inherit its environment, so they lose these too. One that needs a variable is given it in its own settings. Commands of the `shell` tool are not affected.
- **Still to check:** the complete list for each tool, against its documentation, and whether `CODEX_ACCESS_TOKEN` signs in to a subscription and is kept too.
- **Docs:** say that keys and addresses are no longer picked up from the environment, and how to pass them.

## 17. Moving a session between providers

- **Today:** a session belongs to one provider for its whole life.
- **Change:** `await session.Switch(new CodexSetup())` keeps the session's identifier, workspace, tools and settings. It requires an idle session with no running background tasks. `Provider` then reports the new one.
- **Inside the library:** a session is bound to one engine for its whole life today. Making that replaceable is most of the work. The stored link's format changes, with a step in `PromptSessionMigration` for existing sessions.
- **Same provider:** a setup of the session's own provider only changes the key or address, and keeps the conversation.
- **Moving the workspace** afterwards must move every conversation in the chain, not only the current one. `Prompter.Move` and `Prompter.Delete` act on a session that is not loaded, through one provider, and have to reach all of them too.
- **Chain:** the stored link keeps every provider conversation the session has had, so history, fork, rewind, usage and delete cover all of it.
- **Handing over:** the new provider starts a new conversation. Its first prompt carries the history within a budget, marked as history and not as instructions. It favours the first and latest instructions, the latest reply, outcomes and file changes, and says what was left out.
- **Budget:** 16,000 tokens by default, but never more than the new model's window has left after the instructions, the tools, the prompt with its files, and room to work (16,000 tokens, or half the window if that is less). A fixed share would not do, since a local model's whole window may be 16,000.
- **Tool calls in it:** a command with its exit code and the end of its output, a file tool with its path, `delegate` and `ask_user` with question and answer, any other tool by name.
- **Until it has arrived:** the handover waits like a note until a prompt has delivered it, so that a first prompt that fails or is cancelled does not lose it.
- **Looking up the rest:** the full history is written to `.liveai-session` when switching, and again on load, since that storage does not outlive the session.
- **Rewinding past a switch** returns to the earlier provider's own conversation, with nothing lost.
- **Switching back** resumes the earlier conversation and hands over only what happened since.
- **Models:** general targets carry over. A named model falls back to a general one.
- **Lost in a move:** thinking, the prompt cache and earlier attachments. The documentation should say so.
- **Not automatic:** the application decides when to switch, for example on a `UsageLimit` failure (item 9).
- **Helpers:** with this in place, a choice of another provider can share context through the same handover.

## 18. Work that ends or stops unseen

- **Today:** the AI is told to wait for every task before it replies. When it does not, nobody hears that the task ended, and after an interrupt the AI does not know which tasks were stopped.
- **Change:**
  - A `PromptTaskEvent` when a background task ends: its identifier, what it ran and how it ended.
  - After an interrupt, the next prompt carries a note naming the tasks that were stopped.
  - An opt-in setting on the session, stored like the others, starts a new turn with the result of a task that ends while the session is idle. It is off by default, since it uses tokens without a prompt.
- **Not for stopped tasks:** a task the AI or an interrupt stopped never starts a turn.
- **Tasks lost with a session:** background tasks end when a session is closed, and the AI of a loaded session still believes that they run. Store the running tasks with the session, and name them in a note with the first prompt after `Load`. After a crash, a shell command may still be running (item 19), so the note says that the tasks can no longer be followed, not that they ended.
- **Turns the library ended:** when the library ends a turn itself, such as after the retry budget (item 10), the next prompt carries a note saying that the user did not stop it. Claude Code records every interrupt as "[Request interrupted by user]".

## 19. No AI left running after the application is killed

- **Today:** a normal exit ends the AI's processes. After a crash or a kill, each tool only notices that its input has closed. **Checked**, without the Perl process in between: Codex 0.180.0 and OpenCode 2.2.5 then end within a second. Claude Code went on sending model requests for at least 25 seconds, until it was ended by hand.
- **Change:** Claude needs it, and the other providers get the same safeguard. For the AI's processes, the Perl process also notices that the application is gone, by its parent process changing, and ends the whole process group. Windows uses a job object. Commands of the `shell` tool stay as they are.
- **Not covered:** systems without Perl.
- **Done when:** a test for every provider kills a host process and finds nothing left running.

## 20. GitHub Copilot provider

- **Public:** `CopilotSetup` (`Models`, and an optional GitHub token as `ApiKey`), `PromptProvider.Copilot`, and `CopilotCommand`, `CopilotConfigFolder` and `CopilotApiKey` on the environment.
- **Process:** `CopilotEngine` and `CopilotProcess` drive `copilot --headless --stdio` over its JSON-RPC protocol, one long-lived process per session. The SDK is not used, in line with the rule that the tools are driven directly.

**Checked** against runtime 1.0.129 with a fake model and tool server, driven through the Node SDK:

- Only the session's MCP tools reach the model. Planted hooks, user instructions and extra MCP servers are ignored.
- Resume, recovery after a killed process, interrupt, steering, fork, rewind, compaction, context reading, history, delete and moving folders work.
- Images, effort changes, thinking deltas, token usage and notes work. A JSON schema is passed to the model, and item 14 checks the answer.
- The GitHub CLI sign-in is found with a private configuration folder, and limit windows can be read.

**How to build the parts that have a trap:**

| Area | Approach |
|---|---|
| Allowing tools | Allow `mcp:*` and disable `github-mcp-server`. Allowing per server does not work, and without the disabling GitHub's tools appear |
| Safe defaults | The SDK's `empty` mode is partly set on its side. Set each of those defaults explicitly and test that none is missing. Start it with `--no-auto-update`, and set `fetchManagedSettings`, without which a company's rules are ignored. Leave the system keychain on, so that Copilot's own sign-in can be found |
| System prompt | Remove the coding sections one by one. Replacing the whole prompt drops `AGENTS.md`. Put the library's instructions in `last_instructions` |
| Notes | Put them in the prompt and give the user's own text as `displayPrompt`. The note call starts a model turn of its own when the session is idle |
| Fork and rewind | Fork up to an event id, which is excluded, so pass the id of the next prompt. The original is left as it was |
| Context | The call needs the model's limits passed in |
| Web search | No built-in search appeared, so use `search_web` or the application's service (item 12) |
| Models and efforts | List only what the account can use, and map capability and effort onto those, as for every provider. Copilot Free and Student allow only `auto`, which the model list must report even when the runtime returns none |

**Still to check**, in a spike before the rest:

- The same behavior through the raw protocol.
- At what length it cuts a tool result, and how to raise that (item 6).
- Sign-in through Copilot's own login, not only the GitHub CLI.
- On a paid plan: that hosted models follow the schema and effort settings, whether they bring a web search, and whether any further built-in tools appear.

**Shared work:** Copilot gets the interrupt deadline, typed failures, retry and model change events, recordings, helper choices, the shared search name and service, checked structured output, switching, background task events, per-call cancelling, usage of failed prompts, keeping unread input, the notes about lost work and the end with a killed application like the other providers. Its messages for these, from T3 Code's source and still to be recorded:

- **Failure:** `session.error` with `errorType`, `errorCode`, `message` and `retryAfterSeconds`. Copilot can still recover after it, so T3 Code waits 5 seconds before it gives up. A missing sign-in has the `errorType` `query`.
- **Retry:** `assistant.turn_retry` with a `reason`, without a count or a delay.
- **Model change:** `session.model_change` with `newModel` and a `cause`, such as `rate_limit_auto_switch` or `refusal_fallback`.

**Tests:** a stand-in script and the shared suite (item 4), against it and against the real program.

**Versions:** `Test` reads the runtime's version, refuses one below the lowest supported and reports the highest tested.

**Release:** call the provider experimental until the paid plan checks are done.

**Size:** about 1,800 to 2,500 lines plus tests.

## Copilot steps

1. Spike: the raw protocol, sign-in and tool lockdown.
2. Core: prompts, tools, resume, interrupt, steering and failures.
3. Parity: fork, history, delete, moving folders, compaction, context, model list and ranking, usage and limits, notes, web search, images and schema.
4. Finish: tests, documentation, `Test` support.
