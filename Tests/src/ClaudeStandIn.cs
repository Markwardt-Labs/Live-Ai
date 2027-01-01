namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Stands in for <c>claude</c>, keeping each conversation in a file as the tool does, so that what was resumed, branched or rewound shows in what the AI is given.
/// </summary>
internal sealed class ClaudeStandIn : ProviderHarness
{
    private readonly ClaudeEngine engine;

    public ClaudeStandIn()
        => engine = new ClaudeEngine(Temp.Script("claude", """
            if [ "$1" = "--version" ]; then exit 0; fi
            echo $$ >> "$PWD/pids.txt"
            if [ -f "$PWD/stay" ]; then trap '' HUP INT TERM; sleep 600 & echo $! >> "$PWD/pids.txt"; fi
            printf '%s\n' "$@" > "$PWD/args.txt"
            dir="$CLAUDE_CONFIG_DIR/projects/p"
            mkdir -p "$dir"
            resume=; fork=; at=; model=; partial=; good=; bad=
            while [ $# -gt 0 ]; do
              case "$1" in
              --resume) resume=$2; shift;;
              --model) model=$2; shift;;
              --fork-session) fork=1;;
              --include-partial-messages) partial=1;;
              --mcp-config) good=$(grep -c '"good"' "$2"); bad=$(grep -c '"bad"' "$2"); shift;;
              --resume-session-at) at=$2; shift;;
              esac
              shift
            done
            next() { n=$(( $(cat "$PWD/counter" 2>/dev/null || echo 0) + 1 )); echo $n > "$PWD/counter"; }
            if [ -n "$resume" ] && [ -z "$fork" ]; then sid=$resume; else
              next; sid=cc-$n
              : > "$dir/$sid.jsonl"
              if [ -n "$fork" ]; then
                if [ -n "$at" ]; then sed "/\"uuid\":\"$at\"/q" "$dir/$resume.jsonl"; else cat "$dir/$resume.jsonl"; fi | sed "s/\"sessionId\":\"$resume\"/\"sessionId\":\"$sid\"/g" > "$dir/$sid.jsonl"
              fi
            fi
            record() { printf '{"type":"%s","uuid":"%s","sessionId":"%s","timestamp":"%s","message":{"role":"%s","content":%s}}\n' "$1" "$2" "$sid" "$(date -u +%Y-%m-%dT%H:%M:%S.%3NZ)" "$1" "$3" >> "$dir/$sid.jsonl"; }
            # What the conversation takes since it was last compacted.
            size() { awk '/<command-name>\/compact/ { size = 0; next } { size += length($0) } END { print int(size / 4) }' "$dir/$sid.jsonl"; }
            input() {
              printf '%s' "$model" > "$PWD/model.txt"
              uuid=$(printf '%s' "$1" | sed -n 's/.*"uuid":"\([^"]*\)".*/\1/p')
              text=$(printf '%s' "$1" | grep -o 'mk-[a-z]*-[a-z]*' | tail -n 1)
              if [ -z "$uuid" ]; then next; uuid=u$n; fi
              said=$(printf '%s' "$1" | sed -n 's/.*"content":\("\([^"\\]\|\\.\)*"\).*/\1/p')
              if [ "$said" = '"/compact"' ]; then said='"<command-name>/compact</command-name>"'; fi
              if [ -z "$begun" ]; then begun=1; echo "{\"type\":\"system\",\"subtype\":\"init\",\"session_id\":\"$sid\"}"; fi
              record user "$uuid" "${said:-\"$text\"}"
              grep '^{"type":"user"' "$dir/$sid.jsonl" | grep -o 'mk-[a-z]*-[a-z]*' > "$PWD/seen.txt"
              echo "{\"type\":\"user\",\"isReplay\":true,\"uuid\":\"$uuid\",\"message\":{}}"
            }
            answer() {
              next
              record assistant "a$n" "[{\"type\":\"text\",\"text\":\"re:$text\"}]"
              echo "{\"type\":\"assistant\",\"session_id\":\"$sid\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"re:$text\"}]}}"
              echo "{\"type\":\"result\",\"is_error\":false,\"session_id\":\"$sid\",\"usage\":{\"input_tokens\":10,\"output_tokens\":1}}"
            }
            # The names of the servers of the tests say how they do.
            servers() {
              list=
              if [ "${good:-0}" != 0 ]; then list="{\"name\":\"good\",\"status\":\"connected\"}"; fi
              if [ "${bad:-0}" != 0 ]; then list="$list${list:+,}{\"name\":\"bad\",\"status\":\"failed\"$1}"; fi
            }
            while IFS= read -r line; do
              printf '%s\n' "$line" >> "$PWD/inputs.txt"
              case "$line" in
              *'"type":"control_request"'*)
                rid=$(printf '%s' "$line" | sed -n 's/.*"request_id":"\([^"]*\)".*/\1/p')
                found=
                case "$line" in
                *'"subtype":"set_model"'*) model=$(printf '%s' "$line" | sed -n 's/.*"model":"\([^"]*\)".*/\1/p');;
                *'"subtype":"mcp_status"'*) sleep 0.2; servers ',"error":"refused"'; found="\"mcpServers\":[$list]";;
                *'"subtype":"get_context_usage"'*) found="\"totalTokens\":$(size),\"maxTokens\":200000";;
                esac
                echo "{\"type\":\"control_response\",\"response\":{\"subtype\":\"success\",\"request_id\":\"$rid\",\"response\":{$found}}}"
                continue;;
              *'"type":"user"'*)
                servers
                echo "{\"type\":\"system\",\"subtype\":\"init\",\"session_id\":\"$sid\",\"mcp_servers\":[$list]}"
                input "$line";;
              *) continue;;
              esac
              retry() { echo "{\"type\":\"system\",\"subtype\":\"api_retry\",\"attempt\":1,\"max_retries\":10,\"retry_delay_ms\":10,\"error_status\":$1,\"error\":\"$2\"}"; }
              structured() { echo "{\"type\":\"result\",\"is_error\":false,\"session_id\":\"$sid\",\"structured_output\":{\"word\":$1}}"; }
              case "$line" in
              *'Your answer does not follow'*)
                case "$(tail -n 1 "$PWD/seen.txt")" in mk-wrong-*) structured 1;; *) structured '"mended"';; esac
                continue;;
              esac
              case "$line" in
              *'"/compact"'*)
                if [ -f "$PWD/broken" ]; then
                  echo "{\"type\":\"system\",\"subtype\":\"status\",\"status\":null,\"compact_result\":\"failed\",\"compact_error\":\"no summary\",\"session_id\":\"$sid\"}"
                  echo "{\"type\":\"result\",\"is_error\":false,\"session_id\":\"$sid\"}"
                  continue
                fi;;
              esac
              case "$text" in
              mk-note-*)
                stream() { if [ -n "$partial" ]; then echo "{\"type\":\"stream_event\",\"event\":{$1}}"; fi; }
                whole() { if [ -z "$partial" ]; then echo "{\"type\":\"assistant\",\"session_id\":\"$sid\",\"message\":{\"id\":\"m$text\",\"usage\":{\"input_tokens\":10,\"output_tokens\":1},\"content\":[$1]}}"; fi; }
                block() {
                  stream "\"type\":\"content_block_start\",\"content_block\":{\"type\":\"thinking\"}"
                  stream "\"type\":\"content_block_delta\",\"delta\":{\"type\":\"thinking_delta\",\"thinking\":\"$1\"}"
                  stream "\"type\":\"content_block_stop\""
                  whole "{\"type\":\"thinking\",\"thinking\":\"$1\"}"
                  next; echo "{\"type\":\"assistant\",\"uuid\":\"a$n\",\"sessionId\":\"$sid\",\"message\":{\"id\":\"m$text\",\"role\":\"assistant\",\"content\":[{\"type\":\"thinking\",\"thinking\":\"$1\"}]}}" >> "$dir/$sid.jsonl"
                }
                stream "\"type\":\"message_start\",\"message\":{}"
                block why
                block "note:$text"
                stream "\"type\":\"content_block_start\",\"content_block\":{\"type\":\"tool_use\"}"
                whole "{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"mcp__liveai__gate\",\"input\":{}}"
                next; echo "{\"type\":\"assistant\",\"uuid\":\"a$n\",\"sessionId\":\"$sid\",\"message\":{\"id\":\"m$text\",\"role\":\"assistant\",\"content\":[{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"mcp__liveai__gate\",\"input\":{}}]}}" >> "$dir/$sid.jsonl"
                stream "\"type\":\"message_stop\""
                answer;;
              mk-auth-*)
                retry 401 authentication_failed
                while IFS= read -r line; do
                  case "$line" in
                  *'"subtype":"interrupt"'*) echo "{\"type\":\"result\",\"is_error\":true,\"subtype\":\"error_during_execution\",\"session_id\":\"$sid\"}"; break;;
                  esac
                done;;
              mk-part-*)
                if [ -n "$partial" ]; then
                  echo "{\"type\":\"stream_event\",\"session_id\":\"$sid\",\"event\":{\"type\":\"message_start\",\"message\":{}}}"
                  echo "{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_start\",\"content_block\":{\"type\":\"text\"}}}"
                  for piece in part: "$text"; do echo "{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"$piece\"}}}"; done
                fi
                : > "$PWD/part"; : > "$PWD/busy"
                while IFS= read -r line; do
                  case "$line" in
                  *'"subtype":"interrupt"'*)
                    if [ -z "$partial" ]; then echo "{\"type\":\"assistant\",\"session_id\":\"$sid\",\"message\":{\"id\":\"m$text\",\"content\":[{\"type\":\"text\",\"text\":\"part:$text\"}]}}"; fi
                    echo "{\"type\":\"result\",\"is_error\":true,\"subtype\":\"error_during_execution\",\"session_id\":\"$sid\"}"; break;;
                  esac
                done;;
              mk-window-*) echo "{\"type\":\"rate_limit_event\",\"session_id\":\"$sid\",\"rate_limit_info\":{\"status\":\"allowed\",\"rateLimitType\":\"five_hour\",\"utilization\":0.5,\"resetsAt\":1900000000}}"; answer;;
              mk-flaky-*) retry 429 rate_limit; answer;;
              mk-fail-*) echo "{\"type\":\"result\",\"is_error\":true,\"session_id\":\"$sid\",\"result\":\"the model failed\"}";;
              mk-json-*) structured "\"$text\"";;
              mk-mend-*|mk-wrong-*) structured 1;;
              mk-work-*)
                : > "$PWD/busy"
                while [ ! -f "$PWD/release" ]; do sleep 0.02; done
                answer;;
              mk-hold-*)
                : > "$PWD/busy"
                while IFS= read -r line; do
                  case "$line" in
                  *'"subtype":"interrupt"'*) echo "{\"type\":\"result\",\"is_error\":true,\"subtype\":\"error_during_execution\",\"session_id\":\"$sid\"}"; break;;
                  *'"type":"user"'*)
                    printf '%s\n' "$line" >> "$PWD/inputs.txt"
                    input "$line"
                    case "$line" in *'A status update is due'*) continue;; esac
                    while [ ! -f "$PWD/release" ]; do sleep 0.02; done
                    answer; break;;
                  esac
                done;;
              *) answer;;
              esac
            done
            if [ -f "$PWD/stay" ]; then while :; do sleep 0.1; done; fi
            """), Temp.Combine("claude-state")) { LogFolder = Temp.Combine("claude-logs") };

    public override IPromptEngine Engine => engine;

    public override string Asked => File.ReadAllText(Temp.Combine("model.txt"));

    public override PromptSetup Setup(string workspace)
        => new ClaudeSetup { WorkspacePath = workspace, ApiKey = "key" };

    public override HostedSession Host(string workspace)
        => new() { Provider = PromptProvider.Claude, IsInstalled = false, Command = Temp.Combine("claude"), State = Temp.Combine("claude-state"), Setup = Setup(workspace), Data = Temp.Combine("data"), Busy = Temp.Combine("busy") };

    public override string Given()
        => File.ReadAllText(Temp.Combine("inputs.txt"));

    public override IReadOnlyList<string> Seen()
        => File.ReadAllLines(Temp.Combine("seen.txt"));

    // Claude Code is told with each tool, which the tests of the tool server cover.
    public override Task CheckLongResults(IPromptSession session)
        => Task.CompletedTask;

    public override async Task CheckOwnSearch(IPromptSession session, RecordingSearch search)
    {
        List<string> arguments = [.. await File.ReadAllLinesAsync(Temp.Combine("args.txt"))];

        Assert.Equal(string.Empty, arguments[arguments.IndexOf("--tools") + 1]);
        Assert.DoesNotContain("WebSearch", arguments[arguments.IndexOf("--allowedTools") + 1], StringComparison.Ordinal);
    }

    public override async Task CheckLockdown()
    {
        List<string> arguments = [.. await File.ReadAllLinesAsync(Temp.Combine("args.txt"))];

        Assert.Equal(string.Empty, arguments[arguments.IndexOf("--tools") + 1]);
        Assert.Equal("dontAsk", arguments[arguments.IndexOf("--permission-mode") + 1]);
        Assert.Contains("--strict-mcp-config", arguments);
        Assert.All(arguments[arguments.IndexOf("--allowedTools") + 1].Split(','), tool => Assert.StartsWith("mcp__liveai", tool));
    }
}
