namespace Markwardt.LiveAi;

/// <summary>
/// Image generation with the OpenAI image API, or a proxy or router that copies it. The AI chooses between two capabilities through the capability argument of its tool; which model each one is can be named, and is otherwise the newest the key can use.
/// </summary>
public sealed record OpenAiImageSetup : PromptImageSetup
{
    /// <summary>
    /// Gets the OpenAI API key, which is needed to make an image. It is only sent to OpenAI and is never logged, and an error message the service gives leaves it out. It lives in the environment (<see cref="PromptEnvironment.ImageGeneration" />) and is not stored with the sessions that use it.
    /// </summary>
    public required string ApiKey { get; init; }

    /// <summary>
    /// Gets the image model for each capability, by name. A capability without a name uses the newest model of its kind the key can use (Flare for <see cref="PromptImageCapability.Fast" />, Sunburst for <see cref="PromptImageCapability.Strong" />). A named model is used as named, and what the service says when it refuses it is reported.
    /// </summary>
    public PromptImageModels? Models { get; init; }

    /// <summary>
    /// Gets the address of the API with its version path, such as that of a proxy or router, or <see langword="null" /> for OpenAI's.
    /// </summary>
    public Uri? BaseUrl { get; init; }

    /// <summary>
    /// Describes the members for <see cref="object.ToString" />, with the API key hidden, so it does not end up in a log or a failure message.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    protected override bool PrintMembers(StringBuilder builder)
    {
        builder.Append("ApiKey = ").Append(ApiKey is null ? string.Empty : "***").Append(", Models = ").Append(Models).Append(", BaseUrl = ").Append(BaseUrl);
        return true;
    }
}
