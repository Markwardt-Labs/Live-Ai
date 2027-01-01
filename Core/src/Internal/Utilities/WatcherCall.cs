namespace Markwardt.LiveAi;

/// <summary>
/// The call of a watcher, which everything the watcher starts can be told by for as long as the call lasts. What waits for the watchers does not wait then, since the watcher may in turn be waiting for it. It is shared by all sessions, as the watcher of one can ask something of another.
/// </summary>
internal sealed class WatcherCall
{
    private static readonly AsyncLocal<WatcherCall?> current = new();

    /// <summary>
    /// Gets a value indicating whether the code that asks was started by a watcher that has not returned yet.
    /// </summary>
    public static bool IsCurrent => current.Value is { isOver: false };

    /// <summary>
    /// Calls a watcher.
    /// </summary>
    /// <param name="watcher">The call.</param>
    public static void Run(Action watcher)
    {
        WatcherCall call = new();
        current.Value = call;

        try
        {
            watcher();
        }
        finally
        {
            call.isOver = true;
            current.Value = null;
        }
    }

    private volatile bool isOver;
}
