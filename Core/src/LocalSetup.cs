namespace Markwardt.LiveAi;

/// <summary>
/// The setup of a session that runs a model served by a model server on this machine or the network (Ollama, LM Studio, llama.cpp or any other that speaks the OpenAI compatible API), driven through OpenCode. A session needs the model to run, as <see cref="Model" /> or <see cref="Models" />, since which one it is cannot be known about a server; <see cref="IPrompter.ListModels(PromptSetup, CancellationToken)" /> lists them with only the server given. All of it is stored with the session.
/// </summary>
public sealed record LocalSetup : PromptSetup
{
    /// <summary>
    /// Gets the address of the OpenAI compatible API of Ollama on its usual port, which is used when a setup gives no other.
    /// </summary>
    public static Uri DefaultServer { get; } = new("http://localhost:11434/v1");

    /// <summary>
    /// Gets the address of the server's OpenAI compatible API, including its version path, or <see langword="null" /> for <see cref="DefaultServer" />.
    /// </summary>
    public Uri? Server { get; init; }

    /// <summary>
    /// Gets the model that runs whatever the capability is, as the server lists it (<c>gemma4:26b</c>), or <see langword="null" /> when <see cref="Models" /> names them. Only one of the two can be given.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// Gets the model that runs for each capability, as the server lists it, or <see langword="null" /> when <see cref="Model" /> is the one for all.
    /// </summary>
    public PromptCapabilityModels? Models { get; init; }

    /// <summary>
    /// Gets the size of the context window for each capability, or <see langword="null" /> for the size the server runs the models with.
    /// </summary>
    public PromptCapabilityContexts? Contexts { get; init; }
}
