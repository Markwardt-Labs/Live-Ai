namespace Markwardt.LiveAi;

/// <summary>
/// The AI called a tool: one of the library's file tools, the shell, one of the caller's tools, or a tool of an external MCP server.
/// </summary>
public sealed record PromptToolCallEvent : PromptEvent
{
    /// <summary>
    /// Gets a value indicating whether the call is the AI answering a request that was mixed into its work (<see cref="PromptRequestMode.Mixed" />), and so is no part of the work itself.
    /// </summary>
    [JsonIgnore]
    public bool IsAnswer => Server == "liveai" && Name == "respond";

    /// <summary>
    /// Gets the identifier that ties the call to its <see cref="PromptToolResultEvent" />.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets the name of the MCP server that offers the tool (<c>liveai</c> for the library's own tools and the caller's), or <see langword="null" /> when the tool belongs to none.
    /// </summary>
    public string? Server { get; init; }

    /// <summary>
    /// Gets the name of the tool.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the arguments the AI gave, which are an empty object when it gave none.
    /// </summary>
    public JsonElement Input { get; init; } = JsonElement.Parse("{}");

    /// <inheritdoc />
    /// <remarks>Inputs are equal when they say the same, however they are written.</remarks>
    public bool Equals(PromptToolCallEvent? other)
        => base.Equals(other) && Id == other.Id && Server == other.Server && Name == other.Name && JsonElement.DeepEquals(Input, other.Input);

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(base.GetHashCode(), Id, Server, Name);
}
