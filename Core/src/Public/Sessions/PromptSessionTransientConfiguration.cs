namespace Markwardt.LiveAi;

/// <summary>
/// What an application plugs into an <see cref="IPromptSession" /> object, besides its stored <see cref="IPromptSessionConfiguration" />: code, connections and what is the application's own matter and not the user's. None of it is stored, so a session that is loaded starts without them and the application sets them again. Like the configuration, they can be changed at any time and are taken together when the next prompt starts, and once the session is disposed every change fails as <see cref="PromptFailureKind.Disposed" />.
/// </summary>
public interface IPromptSessionTransientConfiguration
{
    /// <summary>
    /// Gets the folder the application chose as the temporary folder of the session, <see cref="PromptStorageNames.Temp" />, or <see langword="null" />, which is the default, for one the library makes. It is given when the session is opened (<see cref="PromptSessionOptions.TempFolder" />) and stays until it is closed. It has to be the full path of an existing folder that is apart from the workspace and from the data folder of the library, and it has to be empty, unless a session that did not close left files in it, which a file of the library's there (<c>.liveai-chosen</c>) tells. <b>Everything in it is removed when the session is closed</b>, and what is not used for the retention of <see cref="PromptStorageSettings" /> before that, so give a folder that is for this one session, and put files in it once the session is open. While it is open another session cannot take the folder. The folder itself is never removed, replaced or made, so it can be a mount; when it is gone, the session has no temporary folder. An application that runs the commands elsewhere and gives a <see cref="PromptEnvironment.FileToolCommand" /> gets what is in this folder searched and copied there too.
    /// </summary>
    string? TempFolder { get; }

    /// <summary>
    /// Gets the folder the application chose for what the session storage, <see cref="PromptStorageNames.Session" />, moves to disk, or <see langword="null" />, which is the default, for one the library makes. It is given when the session is opened (<see cref="PromptSessionOptions.SessionStorageFolder" />) under the same conditions as <see cref="TempFolder" />, and the two have to be apart. The library removes the files it wrote there when the session is closed, and nothing else; when the folder is gone, what does not fit stays in memory. Commands do not see the session storage wherever it is.
    /// </summary>
    string? SessionStorageFolder { get; }

    /// <summary>
    /// Gets the functions of the caller's that the AI can call, which can be added to, removed from and cleared. The names of the library's own tools, such as <c>read_file</c>, <c>shell</c> and <c>ask_user</c>, are taken. The library serves them to the AI's tool on a local port, protected by a secret that only that tool gets. A name that is not 1 to 64 letters, digits, underscores and hyphens, is taken or is the name of another tool, and an input schema that arguments cannot be checked against, throw <see cref="ArgumentException" /> when the tool is added. The process of the AI is started again only when a name, a description or a schema changed, not for another handler.
    /// </summary>
    IList<PromptTool> Tools { get; }

    /// <summary>
    /// Gets the external MCP servers the AI can use besides the library's tools, each by name, which can be added to, removed from and cleared. Their tools are offered as they are and the AI may call them all (the tool is told to approve them), so add only servers that deserve that trust. A name is 1 to 64 letters, digits, underscores and hyphens, and is not <c>liveai</c>; a server has either a command or an http(s) address. Adding something that is not allowed throws at once and changes nothing.
    /// </summary>
    IDictionary<string, PromptMcpServer> McpServers { get; }

    /// <summary>
    /// Gets or sets the function that answers the questions of the AI (a <see cref="PromptAsker" />), <see langword="null" /> by default. While it is set, the AI is offered a tool, <c>ask_user</c>, to put a question to the user and get the reply, and the tool calls this function with the question, which may offer options to choose from, checks the answer it gives back against the question and returns it to the AI as the user's reply; the AI waits for it, so the function can take as long as a person does. Without a function the tool is not offered. It is read when a prompt starts to decide whether to offer the tool, and again when the tool is called; a question that arrives when it has been cleared is answered with an error that says no one is there to ask. An exception from the function is returned to the AI as the error of the tool. The name <c>ask_user</c> is taken.
    /// </summary>
    PromptAsker? Asker { get; set; }

    /// <summary>
    /// Gets or sets the application's own web search, <see langword="null" /> by default. While it is set, every provider searches through it and the tool's own search is switched off: the AI is given <c>search_web</c>, backed by it, and an exception from it reaches the AI as the tool's error. Without it each provider uses the best search it has. <see cref="IPromptSessionConfiguration.IsWebAllowed" /> still decides whether the AI can search at all. Helpers use the same search, and a change applies from the next prompt, ending a kept process when the search is set or cleared.
    /// </summary>
    IPromptSearch? Search { get; set; }

    /// <summary>
    /// Gets or sets the service that makes the images of this session, used in place of the environment's (<see cref="PromptEnvironment.ImageGeneration" />), or <see langword="null" />, which is the default, for the environment's. <see cref="IPromptSessionConfiguration.IsImageGenerationAllowed" /> still decides whether the AI gets the tool, and a setup that is not valid is refused like the environment's. Helpers and branches use the same one, and a change applies from the next prompt.
    /// </summary>
    PromptImageSetup? ImageGeneration { get; set; }

    /// <summary>
    /// Gets or sets instructions of the application's own for the AI, <see langword="null" /> by default, such as how its tools are to be used or how answers are shown; blank instructions mean none. They come before those of the user (<see cref="IPromptSessionConfiguration.Instructions" />), from which they are kept apart, so that a user who sees and edits theirs does not see these. They are followed like those: from the next prompt on, and by helpers and branches too.
    /// </summary>
    string? ApplicationInstructions { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the session reports what the AI does in detail, which is the default: the text as it is written (<see cref="PromptDeltaEvent" />), the reasoning (<see cref="PromptThinkingEvent" />), the tool calls with their results (<see cref="PromptToolCallEvent" />, <see cref="PromptToolResultEvent" />) and the live output of commands (<see cref="PromptToolOutputEvent" />). Turning it off saves processor time where the tool can leave the text out, for an application that only wants the messages; what was written of a message that is cut off is then missing where the tool does not tell of it. Everything else is reported as before, and the history keeps the tool calls. A change takes effect with the next prompt, and holds for helpers and branches too.
    /// </summary>
    bool IsDetailReported { get; set; }
}
