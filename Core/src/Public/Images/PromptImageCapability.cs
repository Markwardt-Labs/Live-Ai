namespace Markwardt.LiveAi;

/// <summary>
/// How capable the model that makes an image should be.
/// </summary>
public enum PromptImageCapability
{
    /// <summary>
    /// The everyday model, for most images, final ones included.
    /// </summary>
    Fast,

    /// <summary>
    /// The model for fine detail, such as dense text, and for precise edits.
    /// </summary>
    Strong
}
