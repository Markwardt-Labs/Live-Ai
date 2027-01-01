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

    private string? held;

    private string model = string.Empty;

    private bool isStreaming = true;

    private volatile bool isRunning;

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

        if (message.GetProperty("method").GetString() is "session.create" or "session.resume" && parameters.TryGetProperty("model", out JsonElement started))
        {
            model = started.GetString()!;
        }

        if (message.GetProperty("method").GetString() is "session.create" or "session.resume" && parameters.TryGetProperty("streaming", out JsonElement streaming))
        {
            isStreaming = streaming.GetBoolean();
        }

        // The names of the servers of the tests say how they do.
        if (message.GetProperty("method").GetString() is "session.create" or "session.resume" && parameters.TryGetProperty("mcpServers", out JsonElement servers))
        {
            foreach (JsonProperty server in servers.EnumerateObject().Where(server => server.Name is "good" or "bad"))
            {
                Emit(session, "session.mcp_server_status_changed", new JsonObject { ["serverName"] = server.Name, ["status"] = "pending" });
                Emit(session, "session.mcp_server_status_changed", server.Name == "good" ? new JsonObject { ["serverName"] = "good", ["status"] = "connected" } : new JsonObject { ["serverName"] = "bad", ["status"] = "failed", ["error"] = "refused" });
            }
        }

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
            case "session.model.switchTo":
                model = parameters.GetProperty("modelId").GetString()!;
                Result(id, []);
                break;
            case "session.abort":
                waiting?.Cancel();
                isRunning = false;
                Result(id, []);
                Persist(session, "abort", []);
                Emit(session, "session.idle", new JsonObject { ["aborted"] = true });
                break;
            case "session.history.compact" when File.Exists(Path.Combine(folder, "dies")):
                System.Console.Error.WriteLine("it broke");
                System.Environment.Exit(3);
                break;
            case "session.history.compact" when File.Exists(Path.Combine(folder, "broken")):
                Result(id, new JsonObject { ["success"] = false });
                break;
            case "session.history.compact":
                // Copilot tells what the summary used right before it answers.
                Persist(session, "session.compaction_complete", new JsonObject { ["compactionTokensUsed"] = new JsonObject { ["input"] = 7, ["output"] = 3 } });
                Result(id, new JsonObject { ["success"] = true });
                break;
            case "session.metadata.contextInfo":
                Result(id, new JsonObject { ["contextInfo"] = new JsonObject { ["totalTokens"] = Size(session), ["promptTokenLimit"] = 1000 } });
                break;
            case "sessions.fork":
                Fork(id, session, parameters.TryGetProperty("toEventId", out JsonElement end) ? end.GetString() : null);
                break;
            case "auth.getStatus":
                Result(id, new JsonObject { ["isAuthenticated"] = true });
                break;
            case "account.authenticate.begin":
                Result(id, new JsonObject { ["flowId"] = "flow" });
                break;
            case "account.authenticate.advance":
                bool plain = parameters.TryGetProperty("allowPlaintext", out JsonElement allowed) && allowed.GetBoolean();
                _ = Task.Run(() => SignIn(id, plain));
                break;
            case "account.authenticate.cancel":
                File.WriteAllText(Path.Combine(folder, "canceled"), string.Empty);
                Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = null });
                break;
            case "account.getCurrentAuth":
                Result(id, Account() is { } user ? new JsonObject { ["authInfo"] = new JsonObject { ["type"] = "user", ["host"] = "https://github.com", ["login"] = user, ["copilotUser"] = new JsonObject { ["copilot_plan"] = "individual" } } } : []);
                break;
            case "account.list":
                Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = Account() is { } listed ? new JsonArray(new JsonObject { ["accountId"] = $"id-{listed}", ["login"] = listed }) : [] });
                break;
            case "account.logout":
                File.WriteAllText(Path.Combine(folder, "logged-out"), parameters.GetProperty("accountId").GetString());
                File.Delete(Path.Combine(home, "config.json"));
                Result(id, []);
                break;
            case "models.list":
                Result(id, new JsonObject { ["models"] = new JsonArray(Model("claude-sonnet-5"), Model("claude-haiku-5")) });
                break;
            default:
                Result(id, []);
                break;
        }
    }

    // The code is given at once, and the answer after it once the test has made the file that stands for the person.
    private async Task SignIn(int id, bool plain)
    {
        string started = Path.Combine(folder, "started");

        if (!File.Exists(started))
        {
            await File.WriteAllTextAsync(started, home);
            Result(id, new JsonObject { ["kind"] = "device-code", ["userCode"] = "ABCD-1234", ["verificationUri"] = "https://github.com/login/device", ["expiresIn"] = 899, ["interval"] = 5 });
            return;
        }

        while (!File.Exists(Path.Combine(folder, "approved")))
        {
            await Task.Delay(20);
        }

        string settings = Path.Combine(home, "settings.json");

        if (!plain && !(File.Exists(settings) && (await File.ReadAllTextAsync(settings)).Contains("\"storeTokenPlaintext\":true", StringComparison.Ordinal)))
        {
            Result(id, new JsonObject { ["kind"] = "plaintext-consent-required" });
            return;
        }

        await File.WriteAllTextAsync(Path.Combine(home, "config.json"), "// kept by the tool\n{\"loggedInUsers\":[{\"host\":\"https://github.com\",\"login\":\"before\"},{\"host\":\"https://github.com\",\"login\":\"someone\"}],\"lastLoggedInUser\":{\"host\":\"https://github.com\",\"login\":\"before\"},\"copilotTokens\":{\"https://github.com:someone\":\"secret\"},\"trusted\":true}");
        Result(id, new JsonObject { ["kind"] = "completed", ["account"] = new JsonObject { ["accountId"] = "id-someone", ["login"] = "someone" } });
    }

    private string? Account()
        => File.Exists(Path.Combine(home, "config.json")) && JsonNode.Parse(File.ReadAllText(Path.Combine(home, "config.json")), null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!["lastLoggedInUser"]?["login"]?.GetValue<string>() is { } login ? login : null;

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

        if (steering && File.Exists(Path.Combine(folder, "refuses")))
        {
            Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32603, ["message"] = "The session takes no input." } });
            Hold(session, held!);
            return;
        }

        Result(id, new JsonObject { ["messageId"] = sent });

        if (steering && text.StartsWith("mk-lost-", StringComparison.Ordinal))
        {
            isRunning = false;
            Emit(session, "session.idle", []);
            return;
        }

        Persist(session, "user.message", new JsonObject { ["content"] = said, ["transformedContent"] = prompt, ["messageId"] = sent, ["delivery"] = steering ? "steering" : "idle" });
        File.WriteAllLines(Path.Combine(folder, "seen.txt"), File.ReadAllLines(Events(session)).Select(Given).SelectMany(given => marker.Matches(given).Select(match => match.Value)));

        File.WriteAllText(Path.Combine(folder, "model.txt"), model);

        // A note of the library leaves the turn waiting as it was.
        if (steering && prompt.StartsWith("Note from the host application: A status update", StringComparison.Ordinal))
        {
            return;
        }

        // Input that comes after the end of a turn starts another.
        if (steering && isRunning)
        {
            Hold(session, text);
            return;
        }

        isRunning = true;

        if (prompt.Contains("Your answer does not follow", StringComparison.Ordinal))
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
            case "fenced":
                Say(session, $$"""
                    ```json
                    {"word":"{{text}}"}
                    ```
                    """);
                break;
            case "hold":
                held = text;
                File.WriteAllText(Path.Combine(folder, "busy"), string.Empty);
                break;
            case "part":
                foreach (string piece in isStreaming ? (string[])["part:", text] : [])
                {
                    Emit(session, "assistant.message_delta", new JsonObject { ["messageId"] = "part", ["deltaContent"] = piece });
                }

                File.WriteAllText(Path.Combine(folder, "part"), string.Empty);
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
                isRunning = false;
                Emit(session, "session.idle", []);
                break;
            default:
                Say(session, $"re:{text}");
                break;
        }
    }

    private void Hold(string session, string text)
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

    // What the conversation takes since it was last compacted.
    private int Size(string session)
        => 40 + (File.ReadAllLines(Events(session)).Reverse().TakeWhile(line => !line.Contains("session.compaction_complete", StringComparison.Ordinal)).Sum(line => line.Length) / 4000 * 1000);

    private void Say(string session, string text)
    {
        Persist(session, "assistant.message", new JsonObject { ["content"] = text });
        Emit(session, "assistant.usage", new JsonObject { ["inputTokens"] = 10, ["outputTokens"] = 5, ["cacheReadTokens"] = 4 });
        isRunning = false;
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
