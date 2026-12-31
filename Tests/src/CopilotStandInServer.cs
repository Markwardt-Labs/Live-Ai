namespace Markwardt.LiveAi.Tests;

/// <summary>
/// The program behind <see cref="CopilotStandIn" />: it speaks the JSON-RPC of <c>copilot --headless --stdio</c> and keeps each session in an events file as the tool does, so that what was resumed, forked or rewound shows in what the AI is given.
/// </summary>
/// <param name="folder">The folder of the test, which the markers and logs are in.</param>
internal sealed class CopilotStandInServer(string folder)
{
    private readonly Regex marker = new("mk-[a-z]+-[a-z]+", RegexOptions.CultureInvariant);

    private readonly string home = System.Environment.GetEnvironmentVariable("COPILOT_HOME")!;

    private readonly Stream output = System.Console.OpenStandardOutput();

    private readonly Lock writing = new();

    private CancellationTokenSource? waiting;

    private string? last;

    /// <summary>
    /// Answers requests until the input closes.
    /// </summary>
    public async Task Serve()
    {
        using Stream input = System.Console.OpenStandardInput();
        bool stays = File.Exists(Path.Combine(folder, "stay"));
        List<PosixSignalRegistration> ignored = [];

        if (stays)
        {
            ignored.AddRange(((PosixSignal[])[PosixSignal.SIGHUP, PosixSignal.SIGINT, PosixSignal.SIGTERM]).Select(signal => PosixSignalRegistration.Create(signal, context => context.Cancel = true)));
            using Process child = Process.Start("sleep", ["600"]);
            await File.AppendAllTextAsync(Path.Combine(folder, "pids.txt"), $"{child.Id}\n");
        }

        while (await Read(input) is { } body)
        {
            await File.AppendAllTextAsync(Path.Combine(folder, "inputs.txt"), $"{body}\n");
            using JsonDocument message = JsonDocument.Parse(body);
            Answer(message.RootElement);
        }

        if (stays)
        {
            await Task.Delay(Timeout.Infinite);
        }

        ignored.ForEach(registration => registration.Dispose());
    }

    private async Task<string?> Read(Stream input)
    {
        StringBuilder header = new();
        byte[] one = new byte[1];

        while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await input.ReadAsync(one) == 0)
            {
                return null;
            }

            header.Append((char)one[0]);
        }

        byte[] body = new byte[int.Parse(Regex.Match(header.ToString(), @"\d+").Value, CultureInfo.InvariantCulture)];
        await input.ReadExactlyAsync(body);
        return Encoding.UTF8.GetString(body);
    }

    private void Answer(JsonElement message)
    {
        int id = message.GetProperty("id").GetInt32();
        JsonElement parameters = message.GetProperty("params");
        string session = parameters.TryGetProperty("sessionId", out JsonElement found) ? found.GetString()! : string.Empty;

        switch (message.GetProperty("method").GetString())
        {
            case "session.create":
                Directory.CreateDirectory(Path.GetDirectoryName(Events(session))!);
                Record(session, "session.start", []);
                Result(id, new JsonObject { ["sessionId"] = session });
                break;
            case "session.resume" when !File.Exists(Events(session)):
                Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32603, ["message"] = "Session not found" } });
                break;
            case "session.send":
                Send(id, session, parameters);
                break;
            case "session.abort":
                waiting?.Cancel();
                Result(id, []);
                Persist(session, "abort", []);
                Emit(session, "session.idle", new JsonObject { ["aborted"] = true });
                break;
            case "session.history.compact":
                Result(id, new JsonObject { ["success"] = !File.Exists(Path.Combine(folder, "broken")) });
                break;
            case "session.metadata.contextInfo":
                Result(id, new JsonObject { ["contextInfo"] = new JsonObject { ["totalTokens"] = 40, ["promptTokenLimit"] = 1000 } });
                break;
            case "sessions.fork":
                Fork(id, session, parameters.TryGetProperty("toEventId", out JsonElement end) ? end.GetString() : null);
                break;
            case "auth.getStatus":
                Result(id, new JsonObject { ["isAuthenticated"] = true });
                break;
            case "models.list":
                Result(id, new JsonObject { ["models"] = new JsonArray(Model("claude-sonnet-5"), Model("claude-haiku-5")) });
                break;
            default:
                Result(id, []);
                break;
        }
    }

    private JsonObject Model(string id)
        => new()
        {
            ["id"] = id,
            ["name"] = id,
            ["capabilities"] = new JsonObject { ["supports"] = new JsonObject { ["structured_outputs"] = true, ["vision"] = true, ["toolCalls"] = true } },
            ["supportedReasoningEfforts"] = new JsonArray("low", "medium", "high")
        };

    private void Fork(int id, string session, string? end)
    {
        string fork = Guid.NewGuid().ToString();
        Directory.CreateDirectory(Path.GetDirectoryName(Events(fork))!);
        File.WriteAllLines(Events(fork), File.ReadAllLines(Events(session)).TakeWhile(line => end is null || !line.Contains($"\"id\":\"{end}\"", StringComparison.Ordinal)));
        Result(id, new JsonObject { ["sessionId"] = fork });
    }

    private void Send(int id, string session, JsonElement parameters)
    {
        string prompt = parameters.GetProperty("prompt").GetString()!;
        string said = parameters.TryGetProperty("displayPrompt", out JsonElement display) ? display.GetString()! : prompt;
        bool steering = parameters.GetProperty("mode").GetString() == "immediate";
        string sent = Guid.NewGuid().ToString();
        string text = marker.Matches(prompt) is [.., { Value: string newest }] ? newest : string.Empty;
        Result(id, new JsonObject { ["messageId"] = sent });
        Persist(session, "user.message", new JsonObject { ["content"] = said, ["transformedContent"] = prompt, ["messageId"] = sent, ["delivery"] = steering ? "steering" : "idle" });
        File.WriteAllLines(Path.Combine(folder, "seen.txt"), File.ReadAllLines(Events(session)).Select(Given).SelectMany(given => marker.Matches(given).Select(match => match.Value)));

        if (steering)
        {
            CancellationTokenSource release = waiting = new();
            _ = Task.Run(async () =>
            {
                while (!File.Exists(Path.Combine(folder, "release")))
                {
                    await Task.Delay(20, release.Token);
                }

                Say(session, $"re:{text}");
            });
        }
        else if (prompt.Contains("Your answer does not follow", StringComparison.Ordinal))
        {
            Say(session, last?.StartsWith("mk-wrong-", StringComparison.Ordinal) == true ? """{"word":1}""" : """{"word":"mended"}""");
        }
        else
        {
            last = text;
            string script = Path.Combine(folder, "script.jsonl");

            if (!File.Exists(script))
            {
                React(session, text);
                return;
            }

            foreach (JsonNode happening in File.ReadAllLines(script).Select(line => JsonNode.Parse(line)!))
            {
                Emit(session, happening["type"]!.GetValue<string>(), happening["data"]!.DeepClone().AsObject());
            }
        }
    }

    private void React(string session, string text)
    {
        switch (text.Split('-') is [_, string kind, _] ? kind : string.Empty)
        {
            case "mend" or "wrong":
                Say(session, """{"word":1}""");
                break;
            case "json":
                Say(session, $$"""{"word":"{{text}}"}""");
                break;
            case "hold":
                File.WriteAllText(Path.Combine(folder, "busy"), string.Empty);
                break;
            case "auth":
                Emit(session, "model.call_failure", new JsonObject { ["statusCode"] = 401, ["errorMessage"] = "invalid api key" });
                Emit(session, "assistant.turn_retry", new JsonObject { ["reason"] = "transient_auth_error" });
                break;
            case "flaky":
                Emit(session, "model.call_failure", new JsonObject { ["statusCode"] = 429, ["errorMessage"] = "too many requests" });
                Emit(session, "assistant.turn_retry", new JsonObject { ["reason"] = "rate_limit" });
                Say(session, $"re:{text}");
                break;
            case "fail":
                Emit(session, "model.call_failure", new JsonObject { ["statusCode"] = 400, ["errorMessage"] = "the model failed" });
                Emit(session, "session.error", new JsonObject { ["errorType"] = "query", ["statusCode"] = 400, ["message"] = "the model failed" });
                Emit(session, "session.idle", []);
                break;
            default:
                Say(session, $"re:{text}");
                break;
        }
    }

    private void Say(string session, string text)
    {
        Persist(session, "assistant.message", new JsonObject { ["content"] = text });
        Emit(session, "assistant.usage", new JsonObject { ["inputTokens"] = 10, ["outputTokens"] = 5, ["cacheReadTokens"] = 4 });
        Emit(session, "session.idle", []);
    }

    private string Given(string line)
    {
        using JsonDocument document = JsonDocument.Parse(line);
        return document.RootElement.GetProperty("type").GetString() == "user.message" ? document.RootElement.GetProperty("data").GetProperty("transformedContent").GetString()! : string.Empty;
    }

    private string Events(string session)
        => Path.Combine(home, "session-state", session, "events.jsonl");

    private JsonObject Happening(string type, JsonObject data)
        => new() { ["type"] = type, ["data"] = data, ["id"] = Guid.NewGuid().ToString(), ["timestamp"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) };

    private void Record(string session, string type, JsonObject data)
        => File.AppendAllText(Events(session), $"{Happening(type, data).ToJsonString()}\n");

    private void Persist(string session, string type, JsonObject data)
    {
        JsonObject happening = Happening(type, data);
        File.AppendAllText(Events(session), $"{happening.ToJsonString()}\n");
        Notify(session, happening);
    }

    private void Emit(string session, string type, JsonObject data)
        => Notify(session, Happening(type, data));

    private void Notify(string session, JsonObject happening)
        => Write(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "session.event", ["params"] = new JsonObject { ["sessionId"] = session, ["event"] = happening } });

    private void Result(int id, JsonObject result)
        => Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });

    private void Write(JsonObject message)
    {
        byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());

        lock (writing)
        {
            output.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            output.Write(body);
            output.Flush();
        }
    }
}
