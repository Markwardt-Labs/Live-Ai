namespace Markwardt.LiveAi;

/// <summary>
/// What an interrupt means for the work an <see cref="ITurnTracker" /> follows.
/// </summary>
internal enum TurnInterrupt
{
    /// <summary>
    /// There is nothing the tool could be asked to stop.
    /// </summary>
    Nothing,

    /// <summary>
    /// The tool is asked once it has taken the work, which <see cref="ITurnTracker.Start" /> tells.
    /// </summary>
    Later,

    /// <summary>
    /// The tool is to be asked now.
    /// </summary>
    Now
}
