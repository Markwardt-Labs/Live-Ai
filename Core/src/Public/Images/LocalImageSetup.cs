namespace Markwardt.LiveAi;

/// <summary>
/// Image generation with a Stable Diffusion server on this machine or the network that has the AUTOMATIC1111 API (AUTOMATIC1111 itself or Forge, started with its API on, or another server with that API such as the server of stable-diffusion.cpp). Only how to reach the server is set here: what to draw, the size, the quality, a negative prompt and a seed are for the AI to ask for through its tool.
/// </summary>
public sealed record LocalImageSetup : PromptImageSetup
{
    /// <summary>
    /// Gets the address of the server. It is <c>http://localhost:7860</c> by default.
    /// </summary>
    public Uri Server { get; init; } = new("http://localhost:7860");

    /// <summary>
    /// Gets the checkpoint to load for each capability the AI asks for when it makes an image, by the title the server lists (see <see cref="IPrompter.ListModels(PromptImageSetup, CancellationToken)" />, which needs only the server): one checkpoint for all of them (<see cref="PromptCapabilityModels.All" />) or a different one for each, so the AI can use a fast checkpoint for sketches and a strong one for a final image. To make images it has to be given, because which checkpoint draws them is not something the library can know about a server.
    /// </summary>
    public PromptCapabilityModels? Models { get; init; }
}
