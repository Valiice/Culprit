using System.Globalization;

namespace Culprit.Core.Gc;

public sealed class AllocationTally
{
    private const double BytesPerMegabyte = 1024 * 1024;

    private static readonly string[] Reasons =
    [
        "AllocSmall", "Induced", "LowMemory", "Empty", "AllocLarge", "OutOfSpaceSOH", "OutOfSpaceLOH",
        "InducedNotForced", "Internal", "InducedLowMemory", "InducedCompacting", "LowMemoryHost", "PMFullGC", "LowMemoryHostBlocking",
    ];

    private readonly Dictionary<string, long> bytes = new(StringComparer.Ordinal);

    public void Add(string typeName, long amount) =>
        this.bytes[typeName] = this.bytes.GetValueOrDefault(typeName) + amount;

    public IReadOnlyList<(string Type, long Bytes)> TakeTop(int count)
    {
        var top = this.bytes
            .OrderByDescending(kv => kv.Value)
            .Take(count)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();
        this.bytes.Clear();
        return top;
    }

    public static string Format(IReadOnlyList<(string Type, long Bytes)> top) =>
        string.Join(", ", top.Select(t => string.Format(CultureInfo.InvariantCulture, "{0} {1:0.0}MB", t.Type, t.Bytes / BytesPerMegabyte)));

    public static string ReasonName(int reason) =>
        reason >= 0 && reason < Reasons.Length ? Reasons[reason] : reason.ToString(CultureInfo.InvariantCulture);
}
