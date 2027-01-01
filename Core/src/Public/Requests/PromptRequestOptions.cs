namespace Markwardt.LiveAi;

/// <summary>
/// How a request to a session is made, everything optional: what goes along with any input (the attachments, the notes and the model of <see cref="PromptSendOptions" />) and what only a request has. The rest of how the AI works, such as its tools, belongs to the session and is set on its <see cref="IPromptSession.Configuration" />. Options are only read when the request starts, so one can be kept and used for many requests.
/// </summary>
public sealed record PromptRequestOptions : PromptSendOptions
{
    /// <summary>
    /// Gets the JSON Schema the AI must answer under, whose root must be an object, or <see langword="null" /> for an answer in plain text. The last message is then the answer, as JSON text, checked against the schema: a wrong one is sent back to the AI to be corrected, at most twice, before the request fails as <see cref="PromptFailureKind.InvalidOutput" />. The typed extension methods of <see cref="IPromptSession" /> set it from a type.
    /// </summary>
    public JsonElement? Schema { get; init; }

    /// <summary>
    /// Gets the only values that texts of a structured answer may have in this request, such as the names of what there is right now, or <see langword="null" /> for no limit but that of the schema. The key is the path of the property as it is written in the answer (camel case for a type): names separated by dots, where a list stands for each of its entries, and an empty text for an answer that is itself a text or a list of texts. They become part of the schema, so the AI is told them and a wrong value is corrected like any other mistake. A path that leads to no property, one without values, and values without a schema are refused with an <see cref="ArgumentException" />.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? AllowedValues { get; init; }

    /// <summary>
    /// Gets where the AI answers the request: directly in the main conversation (the default), there when its turn comes, mixed into the work the AI is doing, or in a fork of the conversation. See <see cref="PromptRequestMode" /> for what each allows.
    /// </summary>
    public PromptRequestMode Mode { get; init; }
}
