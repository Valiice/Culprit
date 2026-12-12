using System.Globalization;
using Culprit.Core.Attribution;
using Culprit.Core.Gc;

namespace Culprit;

internal sealed class AllocationReport : IDisposable
{
    private const int TopOwners = 15;
    private const int TracedOwners = 8;
    private const int TopSharedTypes = 5;
    private const int TopThreads = 6;
    private const double MinWindowSeconds = 1;

    private readonly TypeIndex typeIndex;
    private readonly GcListener listener = new();
    private DateTime windowStart = DateTime.UtcNow;

    public AllocationReport(TypeIndex typeIndex)
    {
        this.typeIndex = typeIndex;
    }

    public sealed record Rates(
        IReadOnlyList<Snapshot.Allocation> Owners,
        IReadOnlyList<Snapshot.Allocation> SharedTypes,
        IReadOnlyList<Snapshot.Allocation> Threads);

    public void Dispose() => this.listener.Dispose();

    public Rates TakeWindow(DateTime now, TimeSpan longestWindow)
    {
        var seconds = (now - this.windowStart).TotalSeconds;
        this.windowStart = now;
        var (types, threadBytes) = this.listener.TakeWindow();
        if (seconds < MinWindowSeconds || seconds > longestWindow.TotalSeconds)
        {
            return new Rates([], [], []);
        }

        var owners = AllocationAttribution.ByOwner(types, this.typeIndex.Owner)
            .Take(TopOwners)
            .Select(o => new Snapshot.Allocation(o.Owner, Megabytes.PerSecond(o.Bytes, seconds)))
            .ToList();
        var shared = AllocationAttribution.TopShared(types, this.typeIndex.Owner, TopSharedTypes)
            .Select(t => new Snapshot.Allocation(t.Type, Megabytes.PerSecond(t.Bytes, seconds)))
            .ToList();

        // Runs on the framework thread, so the current thread is the game's main thread.
        var mainThreadId = ThreadNames.CurrentId;
        var threads = threadBytes
            .OrderByDescending(t => t.Bytes)
            .Take(TopThreads)
            .Select(t => new Snapshot.Allocation(ThreadLabel.Of(t.Thread, mainThreadId, ThreadNames.Describe(t.Thread)), Megabytes.PerSecond(t.Bytes, seconds)))
            .ToList();

        Diagnostics.Event(string.Create(
            CultureInfo.InvariantCulture,
            $"ALLOC {seconds:0}s MB/s [{Join(owners.Take(TracedOwners))}] shared=[{Join(shared)}] threads=[{Join(threads)}]"));
        return new Rates(owners, shared, threads);
    }

    private static string Join(IEnumerable<Snapshot.Allocation> allocations) =>
        string.Join(", ", allocations.Select(a => string.Create(CultureInfo.InvariantCulture, $"{a.Owner} {a.MegabytesPerSecond:0.0}")));
}
