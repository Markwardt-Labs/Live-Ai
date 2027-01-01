namespace Markwardt.LiveAi;

/// <summary>
/// Lets one change at a time work on a file, whichever session it comes from.
/// </summary>
internal interface IPathLocks
{
    /// <summary>
    /// Waits until nothing else holds any of the paths, and holds them.
    /// </summary>
    /// <param name="store">The store the paths are in.</param>
    /// <param name="paths">The paths.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>Lets go of the paths when disposed.</returns>
    Task<IDisposable> Hold(IStore store, IReadOnlyList<string> paths, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class PathLocks : IPathLocks
{
    /// <summary>
    /// Gets the locks of this program, which all of its sessions share.
    /// </summary>
    public static IPathLocks Shared { get; } = new PathLocks();

    private readonly ConditionalWeakTable<object, object> numbers = new();

    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);

    // Taking one lock for two spellings of different files costs nothing, while two locks for one file would lose edits.
    private readonly bool ignoresCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    private long last;

    /// <summary>
    /// Gets how many paths are held or waited for.
    /// </summary>
    public int Count
    {
        get
        {
            lock (entries)
            {
                return entries.Count;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IDisposable> Hold(IStore store, IReadOnlyList<string> paths, CancellationToken cancellation = default)
    {
        Held held = new(this);

        try
        {
            // Always in the same order, so that two that need the same paths never wait for each other.
            foreach (string key in paths.Select(path => Key(store.IdentifyPath(path))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                await Enter(key, cancellation);
                held.Keys.Push(key);
            }
        }
        catch
        {
            held.Dispose();
            throw;
        }

        return held;
    }

    private string Key((object? Holder, string Path) identity)
    {
        if (identity.Holder is not { } holder)
        {
            return ignoresCase ? identity.Path.ToUpperInvariant() : identity.Path;
        }

        // A path on the disk starts with a separator or a drive, so it never looks like this one.
        return string.Create(CultureInfo.InvariantCulture, $"{numbers.GetValue(holder, _ => Interlocked.Increment(ref last))}>{identity.Path}");
    }

    private async Task Enter(string key, CancellationToken cancellation)
    {
        Entry? entry;

        lock (entries)
        {
            if (!entries.TryGetValue(key, out entry))
            {
                entries[key] = entry = new Entry();
            }

            entry.Users++;
        }

        try
        {
            await entry.Turn.WaitAsync(cancellation);
        }
        catch
        {
            Leave(key, false);
            throw;
        }
    }

    private void Leave(string key, bool entered)
    {
        lock (entries)
        {
            Entry entry = entries[key];

            if (entered)
            {
                entry.Turn.Release();
            }

            if (--entry.Users == 0)
            {
                entries.Remove(key);
            }
        }
    }

    private sealed class Entry
    {
        public SemaphoreSlim Turn { get; } = new(1, 1);

        public int Users { get; set; }
    }

    private sealed class Held(PathLocks owner) : IDisposable
    {
        public Stack<string> Keys { get; } = [];

        public void Dispose()
        {
            while (Keys.TryPop(out string? key))
            {
                owner.Leave(key, true);
            }
        }
    }
}
