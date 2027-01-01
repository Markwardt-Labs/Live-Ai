namespace Markwardt.LiveAi.Tests;

/// <summary>
/// A fixed thing that is done with a tool, both to record it and to replay it. The prompts are written so that a real model does the same as the <see cref="ScriptedModel" />, which goes by the marker in them.
/// </summary>
internal sealed record TranscriptScenario
{
    public static IReadOnlyList<TranscriptScenario> All { get; } =
    [
        new() { Name = "reply", Prompt = "mk-say-hello. Reply with the single word hello and use no tool." },
        new() { Name = "tool", Prompt = "mk-tool-echo. Call the echo tool once, then reply with the single word done." },
        new() { Name = "schema", Prompt = "mk-json-word. Answer with a JSON object whose word is apple.", Schema = """{"type":"object","properties":{"word":{"type":"string"}},"required":["word"],"additionalProperties":false}""" },
        new() { Name = "interrupt", Prompt = "mk-hold-stop. Call the gate tool once, then reply with the single word done.", Action = TranscriptAction.Interrupt },
        new() { Name = "steer", Prompt = "mk-hold-steer. Call the gate tool once, then reply with the single word done.", Action = TranscriptAction.Steer },
        new() { Name = "resume", Prompt = "mk-say-again. Reply with the single word again and use no tool.", IsResumed = true },
        new() { Name = "compact", Prompt = "mk-say-first. Reply with the single word first and use no tool.", Action = TranscriptAction.Compact },
        new() { Name = "compact-failed", Prompt = "mk-say-first. Reply with the single word first and use no tool.", Action = TranscriptAction.Compact, IsScriptedOnly = true },
        new() { Name = "failure-invalid", Prompt = "mk-fail-now", IsScriptedOnly = true },
        new() { Name = "failure-authentication", Prompt = "mk-auth-now", IsScriptedOnly = true },
        new() { Name = "failure-rate-limit", Prompt = "mk-rate-now", IsScriptedOnly = true },
        new() { Name = "failure-usage-limit", Prompt = "mk-quota-now", IsScriptedOnly = true },
        new() { Name = "failure-overloaded", Prompt = "mk-busy-now", IsScriptedOnly = true },
        new() { Name = "failure-context", Prompt = "mk-full-now", IsScriptedOnly = true }
    ];

    public required string Name { get; init; }

    public required string Prompt { get; init; }

    public string? Schema { get; init; }

    public TranscriptAction Action { get; init; }

    public bool IsResumed { get; init; }

    /// <summary>
    /// Gets a value indicating whether only a scripted model can bring the scenario about.
    /// </summary>
    public bool IsScriptedOnly { get; init; }

    /// <summary>
    /// Does the scenario with a process of the tool.
    /// </summary>
    /// <param name="process">The process.</param>
    /// <param name="model">The model to run.</param>
    /// <param name="settings">The settings of the model.</param>
    /// <param name="release">Lets the gate tool go.</param>
    /// <param name="beforeCompaction">Is run before the conversation is compacted.</param>
    /// <returns>What the library reported.</returns>
    public async Task<IReadOnlyList<JsonNode>> Run(IPromptProcess process, string model, IReadOnlyDictionary<string, string> settings, Action? release = null, Action? beforeCompaction = null)
    {
        List<JsonNode> events = [];
        Task? acting = null;

        try
        {
            await foreach (PromptEngineEvent output in process.Run(new PromptInput { Id = "00000000-0000-4000-8000-900000000001", Text = Prompt, Schema = Schema, Model = model, Settings = settings }))
            {
                events.Add(Describe(output));

                if (output.Event is PromptToolCallEvent && acting is null)
                {
                    acting = Action switch
                    {
                        TranscriptAction.Interrupt => process.Interrupt(),
                        // The answer to the request is read by this enumeration, so it cannot be awaited here.
                        TranscriptAction.Steer => Steer(process, model, settings, release),
                        _ => null
                    };
                }
            }

            if (acting is not null)
            {
                await acting;
            }

            if (Action == TranscriptAction.Compact)
            {
                beforeCompaction?.Invoke();

                await foreach (PromptEngineEvent output in process.Compact())
                {
                    events.Add(Describe(output));
                }
            }
        }
        catch (PromptException exception)
        {
            events.Add(new JsonObject { ["kind"] = "Threw", ["text"] = exception.Message });
        }

        return events;
    }

    private async Task Steer(IPromptProcess process, string model, IReadOnlyDictionary<string, string> settings, Action? release)
    {
        await process.Steer(new PromptInput { Id = "00000000-0000-4000-8000-900000000002", Text = "mk-say-more. Also say the word more.", Model = model, Settings = settings });
        release?.Invoke();
    }

    private JsonNode Describe(PromptEngineEvent output)
    {
        JsonObject described = new() { ["kind"] = output.Kind.ToString() };

        if (output.Text.Length > 0)
        {
            described["text"] = output.Text;
        }

        if (output.Failure is { } failure)
        {
            described["failure"] = JsonSerializer.SerializeToNode(failure);
        }

        if (output.Event is { } happened)
        {
            described["type"] = happened.GetType().Name;
            JsonObject written = JsonSerializer.SerializeToNode(happened, happened.GetType())!.AsObject();
            written.Remove(nameof(PromptEvent.Work));
            described["event"] = written;
        }

        return described;
    }
}
