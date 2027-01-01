namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Stands in for <c>opencode</c>: a script for its commands and a <see cref="FakeOpenCodeServer" /> for its server, over conversations kept in a file each, so that what was resumed, forked or rewound shows in what the AI is given.
/// </summary>
internal sealed class OpenCodeStandIn : ProviderHarness
{
    private static readonly PromptCapabilityModels models = PromptCapabilityModels.All("fake/model") with { Fast = "fake/big" };

    private readonly FakeOpenCodeServer server = new();

    private readonly OpenCodeEngine engine;

    private int sessions;

    private int messages;

    private readonly Lock writing = new();

    private IReadOnlyList<string> seen = [];

    public OpenCodeStandIn()
    {
        File.WriteAllText(Temp.Combine("models.json"), """{"data":[{"providerID":"fake","modelID":"model","id":"model","limit":{"context":32000,"output":4000},"variants":[{"id":"low"},{"id":"high"}]},{"providerID":"fake","modelID":"big","id":"big","limit":{"context":32000,"output":4000},"variants":[{"id":"low"},{"id":"high"}]}]}""");
        string script = Temp.Script("opencode", """
            case "$1" in
            serve)
              echo $$ >> "$PWD/pids.txt"
              if [ -f "$PWD/stay" ]; then trap '' HUP INT TERM; sleep 600 & echo $! >> "$PWD/pids.txt"; fi
              printf '%s' "$OPENCODE_CONFIG_CONTENT" > "$PWD/config.json"
              printf '{"url":"@URL@"}\n'
              cat > /dev/null
              if [ -f "$PWD/stay" ]; then while :; do sleep 0.1; done; fi;;
            session)
              case "$2" in
              delete) rm -f "$PWD/messages-$4.jsonl"; echo deleted;;
              esac;;
            api)
              if [ "$4" = "/api/model" ]; then cat "$PWD/models.json"; exit 0; fi
              source=$(printf '%s' "$4" | cut -d/ -f4)
              case "$4" in
              */message*)
                if [ ! -f "$PWD/messages-$source.jsonl" ]; then echo '{"_tag":"SessionNotFoundError","message":"Session not found"}'; echo "HTTP 404 Not Found" >&2; exit 1; fi
                cursor=$(printf '%s' "$4" | sed -n 's/.*cursor=//p' | tr '_-' '/+')
                while [ $(( ${#cursor} % 4 )) -ne 0 ]; do cursor="$cursor="; done
                newer=$(printf '%s' "$cursor" | base64 -d | sed 's/.*"id":"\([^"]*\)".*/\1/')
                printf '{"data":[%s]}\n' "$(tac "$PWD/messages-$source.jsonl" | if [ -n "$newer" ]; then sed "0,/\"id\":\"$newer\"/d"; else cat; fi | head -n 50 | paste -sd,)"
                exit 0;;
              esac
              before=$(printf '%s' "$6" | sed -n 's/.*"before":"\([^"]*\)".*/\1/p')
              fork=ses_fork_$$
              if [ -n "$before" ]; then sed "/\"id\":\"$before\"/,\$d" "$PWD/messages-$source.jsonl"; else cat "$PWD/messages-$source.jsonl"; fi > "$PWD/messages-$fork.jsonl"
              echo "{\"data\":{\"id\":\"$fork\"}}";;
            esac
            """.Replace("@URL@", server.Url));
        server.OtherMcpServers = ["good", "bad"];
        server.Issue = () =>
        {
            string id = $"ses_{Interlocked.Increment(ref sessions)}";
            File.WriteAllText(Messages(id), string.Empty);
            return id;
        };
        server.History = id => [.. File.ReadAllLines(Messages(id)).Select(line => JsonDocument.Parse(line).RootElement)];
        server.Knows = id => File.Exists(Messages(id));
        server.OnPrompt = Prompted;
        server.OnSteer = (session, body) => Input(session, body.GetProperty("text").GetString()!);
        engine = MakeEngine(script);
    }

    public override IPromptEngine Engine => engine;

    public override string Asked => server.Requests.Last(request => request.Method == "POST" && request.Path.EndsWith("/model", StringComparison.Ordinal)).Body.GetProperty("model").GetProperty("id").GetString()!;

    public static OpenCodeEngine MakeEngine(string script)
        => new(script, [], null, models) { ConnectWait = TimeSpan.FromSeconds(3), PollInterval = TimeSpan.FromMilliseconds(20), RegisterWait = TimeSpan.Zero };

    public override HostedSession Host(string workspace)
        => new() { Provider = PromptProvider.Local, IsInstalled = false, Command = Temp.Combine("opencode"), State = Temp.Path, Setup = Setup(workspace), Data = Temp.Combine("data"), Busy = Temp.Combine("busy") };

    public override PromptSetup Setup(string workspace)
        => new LocalSetup { WorkspacePath = workspace, Models = models };

    public override string Given()
        => string.Join('\n', server.Requests.Where(request => request.Body.ValueKind != JsonValueKind.Undefined).Select(request => request.Body.GetRawText()));

    public override IReadOnlyList<string> Seen()
        => seen;

    public override async Task CheckLongResults(IPromptSession session)
    {
        using JsonDocument config = JsonDocument.Parse(await File.ReadAllTextAsync(Temp.Combine("config.json")));
        JsonElement limits = config.RootElement.GetProperty("tool_output");

        Assert.Equal((2000000, 2000000), (limits.GetProperty("max_lines").GetInt32(), limits.GetProperty("max_bytes").GetInt32()));
    }

    public override async Task CheckLockdown()
    {
        using JsonDocument config = JsonDocument.Parse(await File.ReadAllTextAsync(Temp.Combine("config.json")));
        JsonElement[] permissions = [.. config.RootElement.GetProperty("permissions").EnumerateArray()];

        Assert.Equal(("*", "deny"), (permissions[0].GetProperty("action").GetString(), permissions[0].GetProperty("effect").GetString()));
        Assert.All(permissions[1..], permission => Assert.Equal("liveai_*", permission.GetProperty("action").GetString()));
        Assert.False(config.RootElement.GetProperty("websearch").GetBoolean());
        Assert.Equal("-opencode.tool.skill", Assert.Single(config.RootElement.GetProperty("plugins").EnumerateArray()).GetString());
    }

    public override void RefuseInput()
        => server.RefusesSteered = true;

    public override async Task Crash(bool isAwaited = true)
    {
        await base.Crash(isAwaited);
        server.Drop();
    }

    public override async ValueTask DisposeAsync()
    {
        await server.DisposeAsync();
        await base.DisposeAsync();
    }

    private string Messages(string session)
        => Temp.Combine($"messages-{session}.jsonl");

    private string Marker(JsonElement body)
        => Regex.Matches(body.GetProperty("text").GetString()!, "mk-[a-z]+-[a-z]+")[^1].Value;

    private void Input(string session, string text)
    {
        // Requests are handled side by side, and two that add to the file at once overwrite each other.
        lock (writing)
        {
            int number = Interlocked.Increment(ref messages);
            File.AppendAllText(Messages(session), $"{{\"id\":\"m{number}\",\"type\":\"user\",\"text\":{JsonSerializer.Serialize(text)},\"time\":{{\"created\":{number * 1000}}}}}\n");
            seen = [.. File.ReadAllLines(Messages(session)).Where(line => line.Contains("\"type\":\"user\"", StringComparison.Ordinal)).SelectMany(line => Regex.Matches(line, "mk-[a-z]+-[a-z]+").Select(match => match.Value))];
        }
    }

    private IReadOnlyList<FakeOpenCodeServer.Step> Answer(string session, string text)
    {
        int number = Interlocked.Increment(ref messages);
        File.AppendAllText(Messages(session), $"{{\"id\":\"m{number}\",\"type\":\"assistant\",\"content\":[{{\"type\":\"text\",\"text\":{JsonSerializer.Serialize(text)}}}],\"time\":{{\"created\":{number * 1000}}}}}\n");
        return server.Reply(text, Size(session));
    }

    // What the conversation takes since it was last compacted.
    private int Size(string session)
        => 10 + (File.ReadAllLines(Messages(session)).Reverse().TakeWhile(line => !line.Contains("\"type\":\"compaction\"", StringComparison.Ordinal)).Sum(line => line.Length) / 4);

    private FakeOpenCodeServer.Step Compacted(string session)
    {
        File.AppendAllText(Messages(session), $"{{\"id\":\"m{Interlocked.Increment(ref messages)}\",\"type\":\"compaction\",\"status\":\"completed\",\"tokens\":{{\"input\":900,\"output\":30,\"reasoning\":0}}}}\n");
        return FakeOpenCodeServer.Step.Event("session.compaction.ended", new { tokens = new { input = 900, output = 30, reasoning = 0 } });
    }

    private IReadOnlyList<FakeOpenCodeServer.Step> Prompted(JsonElement body)
    {
        string session = server.Speaking!;

        // A compaction has no text of its own.
        if (!body.TryGetProperty("text", out _))
        {
            return File.Exists(Temp.Combine("broken"))
                ? [FakeOpenCodeServer.Step.Event("session.execution.started", new { }), FakeOpenCodeServer.Step.Event("session.compaction.failed", new { error = new { message = "no summary" } })]
                : [FakeOpenCodeServer.Step.Event("session.execution.started", new { }), Compacted(session), FakeOpenCodeServer.Step.Event("session.execution.succeeded", new { })];
        }

        if (body.GetProperty("text").GetString()!.Contains("Your answer does not follow", StringComparison.Ordinal))
        {
            return Answer(session, seen[^1].StartsWith("mk-wrong-", StringComparison.Ordinal) ? """{"word":1}""" : """{"word":"mended"}""");
        }

        string marker = Marker(body);
        Input(session, body.GetProperty("text").GetString()!);
        FakeOpenCodeServer.Step started = FakeOpenCodeServer.Step.Event("session.execution.started", new { });

        if (marker.StartsWith("mk-fail-", StringComparison.Ordinal))
        {
            return [started, FakeOpenCodeServer.Step.Event("session.execution.failed", new { error = new { message = "the model failed" } })];
        }

        if (marker.StartsWith("mk-auth-", StringComparison.Ordinal))
        {
            return [started, FakeOpenCodeServer.Step.Event("session.retry.scheduled", new { attempt = 2, error = new { type = "provider.auth", message = "no", status = 401 } }), FakeOpenCodeServer.Step.Interrupted()];
        }

        if (marker.StartsWith("mk-part-", StringComparison.Ordinal))
        {
            return
            [
                started,
                FakeOpenCodeServer.Step.Event("session.text.started", new { ordinal = 0 }),
                FakeOpenCodeServer.Step.Event("session.text.delta", new { ordinal = 0, delta = "part:" }),
                FakeOpenCodeServer.Step.Event("session.text.delta", new { ordinal = 0, delta = marker }),
                new FakeOpenCodeServer.Step { Act = () => File.WriteAllText(Temp.Combine("part"), string.Empty) },
                FakeOpenCodeServer.Step.Interrupted()
            ];
        }

        if (marker.StartsWith("mk-flaky-", StringComparison.Ordinal))
        {
            return [started, FakeOpenCodeServer.Step.Event("session.retry.scheduled", new { attempt = 2, error = new { type = "provider.rate-limit", message = "too many requests", status = 429 } }), .. Answer(session, $"re:{marker}").Skip(1)];
        }

        if (marker.StartsWith("mk-hold-", StringComparison.Ordinal))
        {
            return
            [
                started,
                // Said by a step, since only a prompt that plays takes input.
                new FakeOpenCodeServer.Step { Act = () => File.WriteAllText(Temp.Combine("busy"), string.Empty) },
                new FakeOpenCodeServer.Step
                {
                    Held = async () =>
                    {
                        while (!File.Exists(Temp.Combine("release")))
                        {
                            await Task.Delay(20);
                        }

                        return Answer(session, $"re:{seen[^1]}");
                    }
                }
            ];
        }

        if (marker.StartsWith("mk-mend-", StringComparison.Ordinal) || marker.StartsWith("mk-wrong-", StringComparison.Ordinal))
        {
            return Answer(session, """{"word":1}""");
        }

        return Answer(session, marker.StartsWith("mk-json-", StringComparison.Ordinal) ? $"{{\"word\":\"{marker}\"}}" : $"re:{marker}");
    }
}
