namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Runs the scenarios against an installed tool and keeps what passed: with a <see cref="ScriptedModel" /> and a home of its own, or, by hand, with the tool as it is signed in.
/// </summary>
internal sealed class TranscriptRecorder(PromptProvider provider, bool real)
{
    private readonly string instructions = "You are being tested. Do what the message says and nothing more.";

    public async Task Record(TranscriptScenario scenario, string path)
    {
        await using InstalledTool tool = new(provider);
        using TempFolder work = new();
        IPromptEngine engine = !real ? tool.Engine : provider switch { PromptProvider.Claude => new ClaudeEngine(), PromptProvider.Codex => new CodexEngine(), PromptProvider.Copilot => new CopilotEngine(), _ => new OpenCodeEngine() };
        PromptTool echo = PromptTool.Create<NoInput, string>("echo", "Gives back a word.", (_, _) => Task.FromResult("echoed"));
        TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PromptTool gate = PromptTool.Create<NoInput, string>("gate", "Waits until it is let go.", async (_, cancellation) =>
        {
            await released.Task.WaitAsync(cancellation);
            return "released";
        });
        await using IPromptToolServer tools = new PromptToolHost().Start([echo, gate]);

        string model = System.Environment.GetEnvironmentVariable("LIVEAI_RECORD_MODEL") ?? (provider == PromptProvider.Claude ? "haiku" : (await engine.GetModels()).First().Id);
        Dictionary<string, string> settings = provider == PromptProvider.Local ? [] : new() { ["effort"] = "low" };
        PromptEngineStart given = new()
        {
            Model = model,
            Settings = settings,
            WorkingFolder = Directory.CreateDirectory(work.Combine("work")).FullName,
            Instructions = instructions,
            ApiKey = real || provider is PromptProvider.Local or PromptProvider.Copilot ? null : provider == PromptProvider.Claude ? "sk-ant-fake" : "sk-fake",
            Schema = scenario.Schema is { } schema ? JsonDocument.Parse(schema).RootElement : null,
            Servers = [new PromptEngineServer { Name = tools.Endpoint.ServerName, Url = tools.Endpoint.Url, BearerTokenVariable = tools.Endpoint.TokenVariable, BearerToken = tools.Endpoint.Token, Tools = tools.Endpoint.Names }],
            Folder = new PrivateFolder(name: Guid.NewGuid().ToString("N"))
        };
        await engine.Prepare(given);
        ITurnRunner turns = new TurnRunner();
        string? resumed = null;

        if (scenario.IsResumed)
        {
            await using IPromptProcess first = turns.Open(engine, engine.CreatePersistentStart(given), given);

            await foreach (PromptEngineEvent output in first.Run(new PromptInput { Text = "mk-say-first. Reply with the single word first.", Model = model, Settings = settings }))
            {
                resumed = output.Kind == PromptEngineEventKind.Session ? output.Text : resumed;
            }

            given = given with { AiSessionId = resumed ?? throw new InvalidOperationException("The first prompt named no conversation.") };
        }

        TranscriptTrace trace = new();
        ProcessStartInfo start = engine.CreatePersistentStart(given);
        List<string> arguments = [.. Arguments([.. start.ArgumentList])];
        IReadOnlyList<JsonNode> events;

        await using (IPromptProcess process = turns.Open(engine, start, given with { Trace = trace }))
        {
            events = await scenario.Run(process, model, settings, () => released.TrySetResult(), () => tool.Model.IsBroken = scenario.Name == "compact-failed").WaitAsync(TimeSpan.FromMinutes(3));
        }

        TranscriptSanitizer sanitizer = new(work.Path, tool.Temp.Path);
        Transcript transcript = new();
        transcript.Header["version"] = (await engine.ReadVersion())?.ToString();
        transcript.Header["model"] = sanitizer.Text(model);
        transcript.Header["recorded"] = real ? "real" : "scripted";

        if (given.AiSessionId is { } session)
        {
            transcript.Header["session"] = sanitizer.Text(session);
        }

        transcript.Arguments.AddRange(arguments.Select(sanitizer.Text));

        foreach ((bool sent, string message) in trace.Messages)
        {
            if (Kept(message, model) is { } kept)
            {
                transcript.Messages.Add((sent, sanitizer.Line(kept)));
            }
        }

        transcript.Events.AddRange(events.Select(happened => sanitizer.Clean(happened)!));
        await transcript.Save(path);
    }

    /// <summary>
    /// Puts what the files of a start hold in place of their paths, and leaves out the catalog of models, which names a file that Codex writes into its home when it is installed, and the address of the fake model, which only the installed tool is given.
    /// </summary>
    public static IEnumerable<string> Arguments(IReadOnlyList<string> arguments)
        => arguments.Where((argument, index) => !Local(argument) && !(argument == "-c" && index + 1 < arguments.Count && Local(arguments[index + 1]))).Select(argument => argument.StartsWith(SessionTemp.SharedFolder, StringComparison.Ordinal) && File.Exists(argument) ? File.ReadAllText(argument) : argument);

    private static bool Local(string argument)
        => argument.StartsWith("model_catalog_json=", StringComparison.Ordinal) || argument.StartsWith("openai_base_url=", StringComparison.Ordinal);

    // Copilot also reports its account and writes its whole system prompt into the events, none of which the library reads.
    private readonly HashSet<string> copilotEvents =
    [
        "permission.requested", "user.message", "assistant.message_delta", "assistant.reasoning_delta", "assistant.message", "tool.execution_start", "tool.execution_complete", "assistant.usage", "session.usage_info", "session.compaction_start", "session.compaction_complete", "model.call_failure", "assistant.turn_retry", "session.model_change", "session.mcp_server_status_changed", "session.error", "abort", "session.idle"
    ];

    // The library reads only a conversation's events from the server's stream, and only its own provider's models from the server's list, which would else name whatever the computer offers.
    private string? Kept(string message, string model)
    {
        if (provider == PromptProvider.Copilot && JsonNode.Parse(message) is JsonObject notified && notified["method"] is not null && notified["id"] is null)
        {
            return notified["params"]?["event"]?["type"]?.GetValue<string>() is { } kind && copilotEvents.Contains(kind) ? message : null;
        }

        if (provider != PromptProvider.Local || JsonNode.Parse(message) is not JsonObject map)
        {
            return message;
        }

        if (map["event"] is JsonObject happened)
        {
            string type = happened["type"]?.GetValue<string>() ?? string.Empty;
            return type == "server.connected" || type.StartsWith("session.", StringComparison.Ordinal) ? message : null;
        }

        if (map["body"] is JsonValue body && body.TryGetValue(out string? text) && text.Contains("\"providerID\"", StringComparison.Ordinal) && JsonNode.Parse(text) is JsonObject answer && answer["data"] is JsonArray listed)
        {
            string prefix = model.Split('/')[0];
            answer["data"] = new JsonArray([.. listed.Where(entry => entry?["providerID"]?.GetValue<string>() == prefix).Select(entry => entry!.DeepClone())]);
            map["body"] = answer.ToJsonString();
            return map.ToJsonString();
        }

        return message;
    }

    private sealed record NoInput;
}
