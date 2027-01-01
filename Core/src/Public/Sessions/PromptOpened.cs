namespace Markwardt.LiveAi;

/// <summary>
/// What <see cref="IPrompter.LoadOrCreate" /> opened, and what it took.
/// </summary>
public sealed record PromptOpened
{
    /// <summary>
    /// Gets the session, which the caller disposes. Its <see cref="IPromptSession.Id" /> is the one to keep, as it is another than the one asked for when the session is new.
    /// </summary>
    public required IPromptSession Session { get; init; }

    /// <summary>
    /// Gets a value indicating whether the session was created, since there was none to continue. The others are <see langword="false" /> then.
    /// </summary>
    public bool IsNew { get; init; }

    /// <summary>
    /// Gets a value indicating whether the stored session was moved to the workspace of the setup.
    /// </summary>
    public bool IsMoved { get; init; }

    /// <summary>
    /// Gets a value indicating whether the stored session ran with another setup, such as another provider, account, key or model server, and was switched to the one given.
    /// </summary>
    public bool IsSwitched { get; init; }
}
