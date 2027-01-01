namespace Markwardt.LiveAi;

/// <summary>
/// Follows the blocks of the messages one Claude Code process writes, for what a line does not say by itself: that a thinking block ended without text, and that one is a note to the user.
/// </summary>
internal interface IClaudeThinking
{
    /// <summary>
    /// Adds to what was read from a line what follows from the lines before it, and takes out what has to be held back.
    /// </summary>
    /// <param name="line">The line, as the next one the process wrote.</param>
    /// <param name="parsed">What the line reports by itself.</param>
    /// <returns>What is reported for the line.</returns>
    IReadOnlyList<PromptEngineEvent> Apply(string line, IReadOnlyList<PromptEngineEvent> parsed);
}

/// <inheritdoc />
/// <param name="notices">The words of the notices.</param>
/// <remarks>Current models write a note to the user before a tool call, such as what they found and do next, as a thinking block too, which only its position tells apart: it has text, follows another thinking block of the same message and stands directly before a tool call. The text of a block that may be one is held back until the next block shows which it is. A process that does not stream writes every block as a line of its own.</remarks>
internal sealed class ClaudeThinking(PromptNotices notices) : IClaudeThinking
{
    private readonly StringBuilder held = new();

    private string? current;

    private string? previous;

    private bool mayBeNote;

    private bool hasText;

    private bool isStreamed;

    private string? message;

    /// <inheritdoc />
    public IReadOnlyList<PromptEngineEvent> Apply(string line, IReadOnlyList<PromptEngineEvent> parsed)
    {
        if (!line.Contains("\"stream_event\"", StringComparison.Ordinal) && !line.Contains("\"result\"", StringComparison.Ordinal) && (isStreamed || !line.Contains("\"assistant\"", StringComparison.Ordinal)))
        {
            return parsed;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            if (Value(root, "type") == "result")
            {
                return End(parsed);
            }

            bool isMain = !root.TryGetProperty("parent_tool_use_id", out JsonElement parent) || parent.ValueKind == JsonValueKind.Null;

            if (Value(root, "type") == "assistant" && isMain && !isStreamed && root.TryGetProperty("message", out JsonElement written))
            {
                return Whole(written, parsed);
            }

            if (Value(root, "type") != "stream_event" || !isMain || !root.TryGetProperty("event", out JsonElement happened))
            {
                return parsed;
            }

            isStreamed = true;

            switch (Value(happened, "type"))
            {
                case "message_start" or "message_stop":
                    return End(parsed);
                case "content_block_start" when happened.TryGetProperty("content_block", out JsonElement block):
                    current = Value(block, "type");
                    mayBeNote = current == "thinking" && previous == "thinking";
                    hasText = false;

                    if (held.Length == 0)
                    {
                        return parsed;
                    }

                    string text = Take();
                    return current == "tool_use" ? [Event(new PromptDeltaEvent { Text = text }), new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = text }, .. parsed] : [Event(new PromptThinkingEvent { Text = text }), .. parsed];
                case "content_block_delta" when current == "thinking" && parsed.Any(output => output.Event is PromptThinkingEvent):
                    hasText = true;

                    if (!mayBeNote)
                    {
                        return parsed;
                    }

                    held.Append(((PromptThinkingEvent)parsed.First(output => output.Event is PromptThinkingEvent).Event!).Text);
                    return [.. parsed.Where(output => output.Event is not PromptThinkingEvent)];
                case "content_block_stop":
                    bool wasEmpty = current == "thinking" && !hasText;
                    previous = current;
                    current = null;
                    return wasEmpty ? [.. parsed, Event(new PromptNoticeEvent { Text = notices.Thinking })] : parsed;
                default:
                    return parsed;
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return parsed;
        }
    }

    private IReadOnlyList<PromptEngineEvent> Whole(JsonElement written, IReadOnlyList<PromptEngineEvent> parsed)
    {
        if (Value(written, "id") != message)
        {
            message = Value(written, "id");
            previous = null;
            held.Clear();
        }

        string? note = null;

        foreach (JsonElement block in written.GetProperty("content").EnumerateArray())
        {
            string? kind = Value(block, "type");

            if (kind == "tool_use" && held.Length > 0)
            {
                note = held.ToString();
            }

            held.Clear();

            if (kind == "thinking" && previous == "thinking")
            {
                held.Append(Value(block, "thinking"));
            }

            previous = kind;
        }

        int call = parsed.Index().FirstOrDefault(output => output.Item.Event is PromptToolCallEvent, (-1, null!)).Index;
        return note is null || call < 0 ? parsed : [.. parsed.Take(call), new PromptEngineEvent { Kind = PromptEngineEventKind.Reply, Text = note }, .. parsed.Skip(call)];
    }

    // Nothing follows a block that is held back at the end of its message, so it is no note.
    private IReadOnlyList<PromptEngineEvent> End(IReadOnlyList<PromptEngineEvent> parsed)
    {
        current = null;
        previous = null;

        if (!isStreamed)
        {
            held.Clear();
        }

        return held.Length == 0 ? parsed : [Event(new PromptThinkingEvent { Text = Take() }), .. parsed];
    }

    private string Take()
    {
        string text = held.ToString();
        held.Clear();
        return text;
    }

    private PromptEngineEvent Event(PromptEvent output)
        => new() { Kind = PromptEngineEventKind.Event, Event = output };

    private string? Value(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
