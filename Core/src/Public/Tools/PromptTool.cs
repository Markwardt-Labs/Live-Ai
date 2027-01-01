namespace Markwardt.LiveAi;

/// <summary>
/// A function of the caller's that the AI can call while it works on a prompt. The <c>Create</c> methods make one from typed input and output: the input schema is built from the type of the input, in which a <see cref="DescriptionAttribute" /> on a type, a property or a constructor parameter becomes its description, and the output is a text, a <see cref="PromptToolResult" />, or any other object, which is written as JSON. Those that take a <see cref="JsonTypeInfo{T}" /> work in a trimmed application and with native AOT, and make the same schema; of the generated code only the members of the type are used, not the options it was generated with.
/// </summary>
public sealed record PromptTool
{
    /// <summary>
    /// Creates a tool from typed input and output.
    /// </summary>
    /// <typeparam name="TInput">The type of the arguments; it must be written as a JSON object.</typeparam>
    /// <typeparam name="TOutput">The type of the result.</typeparam>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="ArgumentException"><typeparamref name="TInput" /> is not written as a JSON object.</exception>
    [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
    [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
    public static PromptTool Create<TInput, TOutput>(string name, string description, Func<TInput, CancellationToken, Task<TOutput>> handler)
        => Create<TInput, TOutput>(name, description, (input, _, cancellation) => handler(input, cancellation));

    /// <summary>
    /// Creates a tool from typed input and output, whose handler is also given the call, to put out text while it runs.
    /// </summary>
    /// <typeparam name="TInput">The type of the arguments; it must be written as a JSON object.</typeparam>
    /// <typeparam name="TOutput">The type of the result.</typeparam>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="ArgumentException"><typeparamref name="TInput" /> is not written as a JSON object.</exception>
    [RequiresUnreferencedCode("The types are read and written by reflection, which trimming can remove members of. Give their JsonTypeInfo instead.")]
    [RequiresDynamicCode("The types are read and written by code made at run time, which native AOT does not support. Give their JsonTypeInfo instead.")]
    public static PromptTool Create<TInput, TOutput>(string name, string description, Func<TInput, PromptToolCall, CancellationToken, Task<TOutput>> handler)
        => Make(name, description, PromptJson.Reflected<TInput>(), IsWritten<TOutput>() ? PromptJson.Reflected<TOutput>() : null, handler);

    /// <summary>
    /// Creates a tool without input.
    /// </summary>
    /// <typeparam name="TOutput">The type of the result.</typeparam>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    [RequiresUnreferencedCode("The type is read and written by reflection, which trimming can remove members of. Give its JsonTypeInfo instead.")]
    [RequiresDynamicCode("The type is read and written by code made at run time, which native AOT does not support. Give its JsonTypeInfo instead.")]
    public static PromptTool Create<TOutput>(string name, string description, Func<CancellationToken, Task<TOutput>> handler)
        => Create<TOutput>(name, description, (_, cancellation) => handler(cancellation));

    /// <summary>
    /// Creates a tool without input, whose handler is given the call, to put out text while it runs.
    /// </summary>
    /// <typeparam name="TOutput">The type of the result.</typeparam>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    [RequiresUnreferencedCode("The type is read and written by reflection, which trimming can remove members of. Give its JsonTypeInfo instead.")]
    [RequiresDynamicCode("The type is read and written by code made at run time, which native AOT does not support. Give its JsonTypeInfo instead.")]
    public static PromptTool Create<TOutput>(string name, string description, Func<PromptToolCall, CancellationToken, Task<TOutput>> handler)
        => Make(name, description, IsWritten<TOutput>() ? PromptJson.Reflected<TOutput>() : null, handler);

    /// <summary>
    /// Creates a tool from typed input and output that are read and written by generated code.
    /// </summary>
    /// <typeparam name="TInput">The type of the arguments; it must be written as a JSON object.</typeparam>
    /// <typeparam name="TOutput">The type of the result.</typeparam>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="input">How the arguments are read.</param>
    /// <param name="output">How the result is written, which can be <see langword="null" /> for a string or a <see cref="PromptToolResult" />.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="ArgumentException"><typeparamref name="TInput" /> is not written as a JSON object, or how the result is written is needed and missing.</exception>
    public static PromptTool Create<TInput, TOutput>(string name, string description, JsonTypeInfo<TInput> input, JsonTypeInfo<TOutput>? output, Func<TInput, CancellationToken, Task<TOutput>> handler)
        => Create(name, description, input, output, (given, _, cancellation) => handler(given, cancellation));

    /// <summary>
    /// Creates a tool from typed input and output that are read and written by generated code, whose handler is also given the call, to put out text while it runs.
    /// </summary>
    /// <typeparam name="TInput">The type of the arguments; it must be written as a JSON object.</typeparam>
    /// <typeparam name="TOutput">The type of the result.</typeparam>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="input">How the arguments are read.</param>
    /// <param name="output">How the result is written, which can be <see langword="null" /> for a string or a <see cref="PromptToolResult" />.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="ArgumentException"><typeparamref name="TInput" /> is not written as a JSON object, or how the result is written is needed and missing.</exception>
    public static PromptTool Create<TInput, TOutput>(string name, string description, JsonTypeInfo<TInput> input, JsonTypeInfo<TOutput>? output, Func<TInput, PromptToolCall, CancellationToken, Task<TOutput>> handler)
        => Make(name, description, PromptJson.Unified(input), Needed(output), handler);

    /// <summary>
    /// Creates a tool without input whose output is written by generated code.
    /// </summary>
    /// <typeparam name="TOutput">The type of the result.</typeparam>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="output">How the result is written, which can be <see langword="null" /> for a string or a <see cref="PromptToolResult" />.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="ArgumentException">How the result is written is needed and missing.</exception>
    public static PromptTool Create<TOutput>(string name, string description, JsonTypeInfo<TOutput>? output, Func<CancellationToken, Task<TOutput>> handler)
        => Create(name, description, output, (_, cancellation) => handler(cancellation));

    /// <summary>
    /// Creates a tool without input whose output is written by generated code and whose handler is given the call, to put out text while it runs.
    /// </summary>
    /// <typeparam name="TOutput">The type of the result.</typeparam>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="output">How the result is written, which can be <see langword="null" /> for a string or a <see cref="PromptToolResult" />.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="ArgumentException">How the result is written is needed and missing.</exception>
    public static PromptTool Create<TOutput>(string name, string description, JsonTypeInfo<TOutput>? output, Func<PromptToolCall, CancellationToken, Task<TOutput>> handler)
        => Make(name, description, Needed(output), handler);

    /// <summary>
    /// Creates a tool of the library's own, which answers with text.
    /// </summary>
    /// <typeparam name="TInput">The type of the arguments.</typeparam>
    /// <param name="input">How the arguments are read.</param>
    /// <param name="name">The name the AI calls the tool by.</param>
    /// <param name="description">What the tool does and when to use it.</param>
    /// <param name="handler">Runs the tool.</param>
    /// <returns>The tool.</returns>
    internal static PromptTool Library<TInput>(JsonTypeInfo<TInput> input, string name, string description, Func<TInput, CancellationToken, Task<string>> handler)
        => Create(name, description, input, null, handler);

    private static PromptTool Make<TInput, TOutput>(string name, string description, JsonTypeInfo<TInput> input, JsonTypeInfo<TOutput>? output, Func<TInput, PromptToolCall, CancellationToken, Task<TOutput>> handler)
        => new()
        {
            Name = name,
            Description = description,
            InputSchema = PromptJson.Schema(input),
            Handler = async (call, cancellation) => Written(await handler(call.Arguments.Deserialize(input) ?? throw new JsonException("The arguments are null."), call, cancellation), output)
        };

    private static PromptTool Make<TOutput>(string name, string description, JsonTypeInfo<TOutput>? output, Func<PromptToolCall, CancellationToken, Task<TOutput>> handler)
        => new()
        {
            Name = name,
            Description = description,
            InputSchema = JsonElement.Parse("""{"type":"object","properties":{}}"""),
            Handler = async (call, cancellation) => Written(await handler(call, cancellation), output)
        };

    private static PromptToolResult Written<TOutput>(TOutput output, JsonTypeInfo<TOutput>? type)
        => output switch
        {
            PromptToolResult result => result,
            string text => text,
            _ when type is null => string.Empty,
            _ => JsonSerializer.Serialize(output, type)
        };

    private static bool IsWritten<TOutput>()
        => typeof(TOutput) != typeof(string) && typeof(TOutput) != typeof(PromptToolResult);

    private static JsonTypeInfo<TOutput>? Needed<TOutput>(JsonTypeInfo<TOutput>? type)
        => !IsWritten<TOutput>() ? null : type is not null ? PromptJson.Unified(type) : throw new ArgumentException($"How {typeof(TOutput)} is written has to be given.", "output");

    /// <summary>
    /// Gets the name the AI calls the tool by: letters, digits, underscores and hyphens, at most 64 characters, unique among a session's tools.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets what the tool does and when to use it, which is all the AI knows about it besides its input.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// Gets the JSON Schema of the tool's input, whose root must be an object. The arguments are checked against it before <see cref="Handler" /> runs, and a schema that cannot be checked is refused when the tool is added to a session.
    /// </summary>
    public required JsonElement InputSchema { get; init; }

    /// <summary>
    /// Gets the function that runs the tool. An exception becomes an error result that the AI sees, so it can react. The token is this call's own: it is cancelled when the tool cancels the call, when the session is interrupted and when the prompt ends, after which the call is answered as an error whether or not the function has stopped.
    /// </summary>
    public required Func<PromptToolCall, CancellationToken, Task<PromptToolResult>> Handler { get; init; }

    /// <summary>
    /// Gets what the handler is run on, such as the main thread of a game or a user interface, or <see langword="null" /> for the thread pool. A call that is cancelled while it waits for its turn there is not run.
    /// </summary>
    public SynchronizationContext? Context { get; init; }
}
