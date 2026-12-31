namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Plays the tool of a transcript: it gives what the tool gave, each time the library has sent what it sent before that, and keeps what the library sends now.
/// </summary>
internal sealed class TranscriptReplay : IAsyncDisposable
{
    private readonly TempFolder temp = new();

    private readonly Transcript transcript;

    private readonly PromptProvider provider;

    private readonly HttpListener? listener;

    private readonly Channel<HttpListenerContext> requests = Channel.CreateUnbounded<HttpListenerContext>();

    private readonly TaskCompletionSource<Stream> stream = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly List<JsonNode> served = [];

    private readonly CancellationTokenSource closing = new();

    private readonly Task serving = Task.CompletedTask;

    public TranscriptReplay(PromptProvider provider, Transcript transcript)
    {
        this.provider = provider;
        this.transcript = transcript;
        Work = Directory.CreateDirectory(temp.Combine("work")).FullName;

        if (provider == PromptProvider.Local)
        {
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            string url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
            probe.Stop();
            listener = new HttpListener();
            listener.Prefixes.Add($"{url}/");
            listener.Start();
            _ = Task.Run(Accept);
            serving = Task.Run(Serve);
            Engine = new OpenCodeEngine(temp.Script("replay", $$"""
                printf '{"url":"{{url}}"}\n'
                cat > /dev/null
                """), [], null, PromptCapabilityModels.All("local/fake-model")) { RegisterWait = TimeSpan.Zero, PollInterval = TimeSpan.FromMilliseconds(5) };
        }
        else
        {
            StringBuilder script = new(provider == PromptProvider.Codex ? "case \"$1\" in app-server) ;; *) exit 1;; esac\n" : string.Empty);
            string sent = temp.Combine("sent.jsonl");

            foreach ((bool isSent, JsonNode message) in transcript.Messages)
            {
                script.Append(isSent ? $"IFS= read -r line; printf '%s\\n' \"$line\" >> '{sent}'\n" : $"cat <<'LIVEAI'\n{Transcript.Line(message)}\nLIVEAI\n");
            }

            script.Append($"while IFS= read -r line; do printf '%s\\n' \"$line\" >> '{sent}'; done\n");
            string command = temp.Script("replay", script.ToString());
            Engine = provider == PromptProvider.Copilot ? Copilot(command) : provider == PromptProvider.Claude ? new ClaudeEngine(command, temp.Combine("state")) : new CodexEngine(command, Directory.CreateDirectory(temp.Combine("state")).FullName);
        }
    }

    public IPromptEngine Engine { get; }

    public string Work { get; }

    public TranscriptSanitizer Sanitizer => field ??= new(temp.Path);

    /// <summary>
    /// Gets what the library sent, which is complete once its process was disposed.
    /// </summary>
    public IReadOnlyList<string> Sent()
    {
        if (provider == PromptProvider.Local)
        {
            return [.. served.Select(request => Sanitizer.Clean(request)!.ToJsonString())];
        }

        string file = temp.Combine("sent.jsonl");
        return File.Exists(file) ? [.. File.ReadAllLines(file).Select(line => Sanitizer.Line(line).ToJsonString())] : [];
    }

    // Copilot's messages each follow a header that says their length, so each is written as it goes over the pipe.
    private CopilotEngine Copilot(string command)
    {
        string sent = temp.Combine("sent.jsonl");
        StringBuilder script = new();

        foreach ((int number, (bool isSent, JsonNode message)) in transcript.Messages.Index())
        {
            if (isSent)
            {
                script.Append($"IFS= read -r header; IFS= read -r blank; length=${{header#*: }}; head -c \"${{length%?}}\" >> '{sent}'; echo >> '{sent}'\n");
                continue;
            }

            string body = Transcript.Line(message);
            string frame = temp.Combine($"frame-{number}");
            File.WriteAllText(frame, $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
            script.Append($"cat '{frame}'\n");
        }

        script.Append("cat > /dev/null\n");
        temp.Script("replay", script.ToString());
        string? session = transcript.Messages.Where(message => message.Sent).Select(message => message.Message["params"]?["sessionId"]?.GetValue<string>()).FirstOrDefault(id => id is not null);
        return new CopilotEngine(command, Directory.CreateDirectory(temp.Combine("state")).FullName) { ModelServer = new Uri("http://127.0.0.1:1/v1"), NewSessionId = () => session! };
    }

    public async ValueTask DisposeAsync()
    {
        await closing.CancelAsync();
        listener?.Close();
        await serving;
        temp.Dispose();
    }

    private async Task Accept()
    {
        try
        {
            while (true)
            {
                HttpListenerContext context = await listener!.GetContextAsync();

                if (context.Request.Url!.AbsolutePath == "/api/event")
                {
                    context.Response.ContentType = "text/event-stream";
                    context.Response.SendChunked = true;
                    await context.Response.OutputStream.FlushAsync();
                    stream.TrySetResult(context.Response.OutputStream);
                }
                else
                {
                    requests.Writer.TryWrite(context);
                }
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private async Task Serve()
    {
        Dictionary<int, HttpListenerContext> open = [];
        List<(HttpListenerContext Context, JsonObject Request)> waiting = [];

        try
        {
            foreach ((bool isSent, JsonNode message) in transcript.Messages)
            {
                JsonObject map = message.AsObject();

                if (isSent)
                {
                    string route = $"{map["method"]} {map["path"]}";
                    int found;

                    while ((found = waiting.FindIndex(candidate => Sanitizer.Text($"{candidate.Request["method"]} {candidate.Request["path"]}") == route)) < 0)
                    {
                        HttpListenerContext context = await requests.Reader.ReadAsync(closing.Token);
                        string text = await new StreamReader(context.Request.InputStream, Encoding.UTF8).ReadToEndAsync(closing.Token);
                        waiting.Add((context, new JsonObject { ["method"] = context.Request.HttpMethod, ["path"] = context.Request.Url!.PathAndQuery, ["body"] = text.Length > 0 ? JsonNode.Parse(text) : null }));
                    }

                    served.Add(waiting[found].Request);
                    open[map["id"]!.GetValue<int>()] = waiting[found].Context;
                    waiting.RemoveAt(found);
                }
                else if (map["event"] is { } happened)
                {
                    Stream events = await stream.Task.WaitAsync(closing.Token);
                    await events.WriteAsync(Encoding.UTF8.GetBytes($"data: {happened.ToJsonString()}\n\n"), closing.Token);
                    await events.FlushAsync(closing.Token);
                }
                else
                {
                    HttpListenerContext context = open[map["id"]!.GetValue<int>()];
                    context.Response.StatusCode = map["status"]!.GetValue<int>();
                    context.Response.ContentType = "application/json";
                    await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(map["body"] is { } body ? Transcript.Line(body) : string.Empty), closing.Token);
                    context.Response.Close();
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpListenerException or IOException or ObjectDisposedException)
        {
        }
    }
}
