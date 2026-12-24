namespace FiveMServerLauncher.Service;

/// <summary>
/// Gives memory the app no longer uses back to Windows. The runtime keeps freed heap for
/// later allocations, which an idle launcher behind a game never makes. A trim is a full
/// blocking collection, so it is only worth asking for at quiet moments: after a catalog
/// download (tens of MB of decode garbage) and when the window is left.
/// </summary>
public sealed class MemoryTrimmer(Action? trim = null, Func<TimeSpan, Task>? delay = null)
{
    // Lets the work behind the request finish (the browser builds its rows right after a
    // download) and folds a burst of requests into one collection.
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(3);

    private readonly Action _trim = trim ?? CollectAndDecommit;
    private readonly Func<TimeSpan, Task> _delay = delay ?? Task.Delay;
    private int _pending;

    /// <summary>Trims once after a short delay; joins a request that is already waiting.</summary>
    public async Task RequestTrim()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 1)
        {
            return;
        }

        await _delay(SettleTime).ConfigureAwait(false);
        Volatile.Write(ref _pending, 0);
        _trim();
    }

    private static void CollectAndDecommit() =>
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
}
