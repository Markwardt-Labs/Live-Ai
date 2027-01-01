namespace Markwardt.LiveAi;

/// <summary>
/// Image generation with a generator of the application's own, which then makes the images the AI asks for with its <c>generate_image</c> tool. It has no JSON form.
/// </summary>
public sealed record CustomImageSetup : PromptImageSetup
{
    /// <summary>
    /// Gets what makes the images. Sessions may use it at the same time, and the application disposes it where that is needed.
    /// </summary>
    public required IPromptImageGenerator Generator { get; init; }
}
