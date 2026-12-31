namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Stands in for <c>codex app-server</c>, keeping each thread in a rollout file as the tool does, so that what was resumed, forked or rewound shows in what the AI is given.
/// </summary>
internal sealed class CodexStandIn : ProviderHarness
{
    private readonly CodexEngine engine;

    public CodexStandIn()
        => engine = new CodexEngine(Temp.Script("codex", """
            if [ "$1" = "--version" ]; then exit 0; fi
            if [ "$1" = "debug" ]; then exit 0; fi
            echo $$ >> "$PWD/pids.txt"
            if [ -f "$PWD/stay" ]; then trap '' HUP INT TERM; sleep 600 & echo $! >> "$PWD/pids.txt"; fi
            printf '%s\n' "$@" > "$PWD/args.txt"
            dir="$CODEX_HOME/sessions/2026/01/01"
            mkdir -p "$dir"
            next() { n=$(( $(cat "$PWD/counter" 2>/dev/null || echo 0) + 1 )); echo $n > "$PWD/counter"; }
            rollout() { echo "$dir/rollout-2026-01-01T00-00-00-$1.jsonl"; }
            event() { printf '{"timestamp":"%s","type":"event_msg","payload":{%s}}\n' "$(date -u +%Y-%m-%dT%H:%M:%S.%3NZ)" "$1" >> "$(rollout "$tid")"; }
            notify() { echo "{\"method\":\"$1\",\"params\":{\"threadId\":\"$tid\",\"turnId\":\"$turn\",$2}}"; }
            finish() { notify turn/completed "\"turn\":{\"id\":\"$turn\",\"status\":\"$1\"$2}"; }
            say() {
              event "\"type\":\"agent_message\",\"message\":\"$1\""
              notify item/completed "\"item\":{\"type\":\"agentMessage\",\"id\":\"m\",\"text\":\"$1\"}"
              finish completed
            }
            input() {
              text=$(printf '%s' "$line" | grep -o 'mk-[a-z]*-[a-z]*' | tail -n 1)
              client=$(printf '%s' "$line" | sed -n 's/.*"clientUserMessageId":"\([^"]*\)".*/\1/p')
              said=$(printf '%s' "$line" | sed -n 's/.*"type":"text","text":"\(\([^"\\]\|\\.\)*\)".*/\1/p')
              event "\"type\":\"user_message\",\"message\":\"${said:-$text}\""
              grep '"type":"user_message"' "$(rollout "$tid")" | grep -o 'mk-[a-z]*-[a-z]*' > "$PWD/seen.txt"
              notify item/completed "\"item\":{\"type\":\"userMessage\",\"id\":\"u\",\"clientId\":\"$client\",\"content\":[]}"
            }
            while IFS= read -r line; do
              printf '%s\n' "$line" >> "$PWD/inputs.txt"
              id=$(printf '%s' "$line" | sed -n 's/^{"id":\([0-9][0-9]*\),.*/\1/p')
              named=$(printf '%s' "$line" | sed -n 's/.*"threadId":"\([^"]*\)".*/\1/p')
              case "$line" in
              *'"method":"thread/start"'*)
                next; tid=cx-$n
                : > "$(rollout "$tid")"
                echo "{\"id\":$id,\"result\":{\"thread\":{\"id\":\"$tid\"}}}";;
              *'"method":"thread/resume"'*)
                tid=$named
                echo "{\"id\":$id,\"result\":{\"thread\":{\"id\":\"$tid\"}}}";;
              *'"method":"thread/fork"'*)
                last=$(printf '%s' "$line" | sed -n 's/.*"lastTurnId":"\([^"]*\)".*/\1/p')
                next; fork=cx-$n
                awk -v last="$last" 'index($0, "\"type\":\"task_started\"") { if (found) exit; if (last != "" && index($0, "\"turn_id\":\"" last "\"")) found = 1 } { print }' "$(rollout "$named")" > "$(rollout "$fork")"
                echo "{\"id\":$id,\"result\":{\"thread\":{\"id\":\"$fork\"}}}";;
              *'"method":"thread/compact/start"'*)
                echo "{\"id\":$id,\"result\":{}}"
                if [ -f "$PWD/broken" ]; then turn=compaction; finish failed ',"error":{"message":"no summary","codexErrorInfo":"other"}'; fi;;
              *'"method":"turn/start"'*)
                next; turn=turn-$n
                event "\"type\":\"task_started\",\"turn_id\":\"$turn\""
                echo "{\"id\":$id,\"result\":{\"turn\":{\"id\":\"$turn\"}}}"
                input
                case "$line" in
                *'Your answer does not follow'*)
                  case "$(cat "$PWD/last.txt")" in mk-wrong-*) say "{\\\"word\\\":1}";; *) say "{\\\"word\\\":\\\"mended\\\"}";; esac;;
                *) printf '%s' "$text" > "$PWD/last.txt"
                case "$text" in
                mk-mend-*|mk-wrong-*) say "{\\\"word\\\":1}";;
                mk-auth-*) notify error '"willRetry":true,"error":{"message":"Reconnecting... 1/5","codexErrorInfo":{"responseStreamDisconnected":{"httpStatusCode":401}}}';;
                mk-flaky-*) notify error '"willRetry":true,"error":{"message":"Reconnecting... 1/5","codexErrorInfo":{"responseStreamDisconnected":{"httpStatusCode":429}}}'; say "re:$text";;
                mk-fail-*) finish failed ',"error":{"message":"the model failed"}';;
                mk-json-*) say "{\\\"word\\\":\\\"$text\\\"}";;
                mk-hold-*) : > "$PWD/busy";;
                *) say "re:$text";;
                esac;;
                esac;;
              *'"method":"turn/steer"'*)
                echo "{\"id\":$id,\"result\":{\"turnId\":\"$turn\"}}"
                input
                ( while [ ! -f "$PWD/release" ]; do sleep 0.02; done; say "re:$text" ) & waiter=$!;;
              *'"method":"turn/interrupt"'*)
                echo "{\"id\":$id,\"result\":{}}"
                if [ -n "$waiter" ]; then kill $waiter 2>/dev/null; fi
                finish interrupted;;
              *) if [ -n "$id" ]; then echo "{\"id\":$id,\"result\":{}}"; fi;;
              esac
            done
            if [ -f "$PWD/stay" ]; then while :; do sleep 0.1; done; fi
            """), Temp.Combine("codex-state"));

    public override IPromptEngine Engine => engine;

    public override PromptSetup Setup(string workspace)
        => new CodexSetup { WorkspacePath = workspace, ApiKey = "key" };

    public override async Task CheckLongResults(IPromptSession session)
        => Assert.Contains("tool_output_token_limit=2000000", await File.ReadAllLinesAsync(Temp.Combine("args.txt")));

    public override HostedSession Host(string workspace)
        => new() { Provider = PromptProvider.Codex, IsInstalled = false, Command = Temp.Combine("codex"), State = Temp.Combine("codex-state"), Setup = Setup(workspace), Data = Temp.Combine("data"), Busy = Temp.Combine("busy") };

    public override string Given()
        => File.ReadAllText(Temp.Combine("inputs.txt"));

    public override IReadOnlyList<string> Seen()
        => File.ReadAllLines(Temp.Combine("seen.txt"));

    public override async Task CheckOwnSearch(IPromptSession session, RecordingSearch search)
        => Assert.Contains("web_search=\"disabled\"", await File.ReadAllLinesAsync(Temp.Combine("args.txt")));

    public override async Task CheckLockdown()
    {
        string[] arguments = await File.ReadAllLinesAsync(Temp.Combine("args.txt"));

        foreach (string setting in (string[])["features.shell_tool=false", "features.unified_exec=false", "features.multi_agent=false", "features.view_image=false", "tools.update_plan.enabled=false", "agents.enabled=false", "sandbox_mode=\"read-only\"", "approval_policy=\"never\"", "web_search=\"disabled\""])
        {
            Assert.Contains(setting, arguments);
        }
    }
}
