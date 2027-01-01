namespace Markwardt.LiveAi;

/// <summary>
/// What a generator can do beyond a prompt, a size and a quality, which decides what the AI is offered when it asks for an image.
/// </summary>
[Flags]
public enum PromptImageFeatures
{
    /// <summary>
    /// Nothing beyond the basics.
    /// </summary>
    None = 0,

    /// <summary>
    /// It can make an image with a transparent background (<see cref="PromptImageRequest.Transparent" />).
    /// </summary>
    Transparency = 1,

    /// <summary>
    /// It takes a description of what to leave out (<see cref="PromptImageRequest.NegativePrompt" />).
    /// </summary>
    NegativePrompt = 2,

    /// <summary>
    /// It takes a seed that makes an image repeatable (<see cref="PromptImageRequest.Seed" />) and reports the seed it used.
    /// </summary>
    Seed = 4,

    /// <summary>
    /// The generator has models of different capability and can make an image with the one a request asks for.
    /// </summary>
    Capability = 8,

    /// <summary>
    /// It can change an image it is given (<see cref="PromptImageRequest.Images" />). A generator without this is not offered images to edit.
    /// </summary>
    Editing = 16,

    /// <summary>
    /// It takes a mask that marks what of an image to change (<see cref="PromptImageRequest.Mask" />).
    /// </summary>
    Mask = 32,

    /// <summary>
    /// It takes more than one image in a request, the one to edit and others to take things from.
    /// </summary>
    References = 64,

    /// <summary>
    /// It takes how far an edit may move from the original (<see cref="PromptImageRequest.Strength" />).
    /// </summary>
    Strength = 128
}
