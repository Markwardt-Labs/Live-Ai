namespace Markwardt.LiveAi.Tests.Integration;

/// <summary>
/// Feeds what the installed tools really sent to their engines, and compares what the library makes of it and sends back. The transcripts are made by <c>Scripts/Record.cs</c>.
/// </summary>
[Collection("Processes")]
public sealed class TranscriptTests
{
    private static readonly string root = Path.Combine(AppContext.BaseDirectory, "Transcripts");

    public static TheoryData<string, string> Recorded
    {
        get
        {
            TheoryData<string, string> found = [];

            foreach (string path in Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                found.Add(Path.GetFileName(Path.GetDirectoryName(path))!, Path.GetFileNameWithoutExtension(path));
            }

            return found;
        }
    }

    [Theory]
    [MemberData(nameof(Recorded))]
    public async Task ReplayGivesTheRecordedEventsAndSendsTheRecordedMessages(string tool, string name)
    {
        TranscriptScenario scenario = TranscriptScenario.All.Single(candidate => candidate.Name == name);
        Transcript transcript = await Transcript.Load(Path.Combine(root, tool, $"{name}.jsonl"));
        PromptProvider provider = Provider(tool);
        await using TranscriptReplay replay = new(provider, transcript);
        string model = transcript.Header["model"]!.GetValue<string>();
        Dictionary<string, string> settings = provider == PromptProvider.Local ? [] : new() { ["effort"] = "low" };
        PromptEngineStart given = new()
        {
            Model = model,
            Settings = settings,
            WorkingFolder = replay.Work,
            Instructions = "You are being tested. Do what the message says and nothing more.",
            ApiKey = provider is PromptProvider.Local or PromptProvider.Copilot ? null : "key",
            AiSessionId = transcript.Header["session"]?.GetValue<string>(),
            Schema = scenario.Schema is { } schema ? JsonDocument.Parse(schema).RootElement : null,
            Servers = [new PromptEngineServer { Name = "liveai", Url = "http://127.0.0.1:1/mcp", BearerTokenVariable = "LIVEAI_TOOLS_TOKEN", BearerToken = "token", Tools = ["echo", "gate"] }]
        };

        // Copilot gives a model the schema itself only when its list says that the model follows schemas.
        if (provider == PromptProvider.Copilot)
        {
            await replay.Engine.GetModels();
        }

        await replay.Engine.Prepare(given);
        ProcessStartInfo start = replay.Engine.CreatePersistentStart(given);
        IReadOnlyList<string> arguments = [.. TranscriptRecorder.Arguments([.. start.ArgumentList]).Select(replay.Sanitizer.Text)];
        IReadOnlyList<JsonNode> events;

        await using (IPromptProcess process = new TurnRunner().Open(replay.Engine, start, given))
        {
            events = await scenario.Run(process, model, settings).WaitAsync(TimeSpan.FromSeconds(30));
        }

        Assert.Equal(transcript.Arguments, arguments);
        Assert.Equal(Ordered(provider, transcript.Events), Ordered(provider, events.Select(happened => replay.Sanitizer.Clean(happened)!)));
        Assert.Equal(transcript.Messages.Where(message => message.Sent).Select(message => Compared(message.Message)), replay.Sent().Select(line => Compared(JsonNode.Parse(line)!)));
        Assert.Null(replay.Engine.Support!.Refusal(replay.Engine.Identifier, Version.Parse(transcript.Header["version"]!.GetValue<string>())));
    }

    [Fact]
    public void EveryToolHasEveryScenarioRecorded()
        => Assert.All((string[])["claude", "codex", "opencode", "copilot"], tool => Assert.Equal(
            TranscriptScenario.All.Select(scenario => scenario.Name).Order(),
            Directory.EnumerateFiles(Path.Combine(root, tool)).Select(Path.GetFileNameWithoutExtension).Order()));

    [Fact]
    public async Task TranscriptsHoldNothingOfAComputerOrAccount()
    {
        foreach (string path in Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories))
        {
            string text = await File.ReadAllTextAsync(path);

            Assert.DoesNotMatch(@"/(home|Users)/(?!user\b)", text);
            Assert.DoesNotMatch("[0-9a-fA-F]{8}-(?!0000-4000-8000-)[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", text);
            Assert.DoesNotMatch("@(?!example\\.com)[A-Za-z0-9-]+\\.(com|org|net|io|dev)", text);
            Assert.DoesNotContain("Markwardt.LiveAi.Tests", text, StringComparison.Ordinal);
            Assert.DoesNotContain("sk-ant-", text, StringComparison.Ordinal);
        }
    }

    // Run by Scripts/Record.cs, which says where the transcripts go.
    [Fact]
    public async Task Record()
    {
        if (System.Environment.GetEnvironmentVariable("LIVEAI_RECORD") is not { Length: > 0 } folder)
        {
            return;
        }

        bool real = System.Environment.GetEnvironmentVariable("LIVEAI_RECORD_REAL") == "1";
        string[] tools = (System.Environment.GetEnvironmentVariable("LIVEAI_RECORD_TOOLS") is { Length: > 0 } wanted ? wanted : "claude,codex,opencode,copilot").Split(',');
        string? only = System.Environment.GetEnvironmentVariable("LIVEAI_RECORD_SCENARIO");

        foreach (string tool in tools)
        {
            foreach (TranscriptScenario scenario in TranscriptScenario.All.Where(scenario => !(real && scenario.IsScriptedOnly) && (only is null || scenario.Name == only)))
            {
                try
                {
                    await new TranscriptRecorder(Provider(tool), real).Record(scenario, Path.Combine(folder, tool, $"{scenario.Name}.jsonl"));
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException($"Recording {tool}/{scenario.Name} failed.", exception);
                }
            }
        }
    }

    private static PromptProvider Provider(string tool)
        => tool switch { "claude" => PromptProvider.Claude, "codex" => PromptProvider.Codex, "copilot" => PromptProvider.Copilot, _ => PromptProvider.Local };

    // OpenCode says that it took input on its event stream, which can overtake the answer that names that input, so when this is reported, and whether it is reported again at the end, is not fixed.
    private static IEnumerable<string> Ordered(PromptProvider provider, IEnumerable<JsonNode> events)
    {
        List<string> written = [.. events.Select(happened => happened.ToJsonString())];

        if (provider != PromptProvider.Local)
        {
            return written;
        }

        bool IsRead(string happened) => happened.StartsWith("{\"kind\":\"Read\"", StringComparison.Ordinal);
        return written.Where(happened => !IsRead(happened)).Concat(written.Where(IsRead).Distinct().Order(StringComparer.Ordinal));
    }

    // The exchange number of a server request only pairs it with its answer.
    private static string Compared(JsonNode message)
    {
        JsonNode copy = message.DeepClone();

        if (copy is JsonObject map && map.ContainsKey("path"))
        {
            map.Remove("id");
        }

        return copy.ToJsonString();
    }
}
