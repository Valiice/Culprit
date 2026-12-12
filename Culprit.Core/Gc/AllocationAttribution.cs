namespace Culprit.Core.Gc;

public static class AllocationAttribution
{
    public const string Shared = "(runtime or shared types)";

    private static readonly char[] Separators = ['[', ']', ','];

    public static IReadOnlyList<string> CandidateTypeNames(string typeName)
    {
        var names = new List<string> { typeName.Trim() };
        foreach (var part in typeName.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!names.Contains(part))
            {
                names.Add(part);
            }
        }

        return names;
    }

    public static IReadOnlyList<(string Type, long Bytes)> TopShared(IEnumerable<(string Type, long Bytes)> allocations, Func<string, string?> resolveType, int count) =>
        allocations
            .Where(a => OwnerOf(a.Type, resolveType) is null)
            .OrderByDescending(a => a.Bytes)
            .Take(count)
            .ToList();

    public static IReadOnlyList<(string Owner, long Bytes)> ByOwner(IEnumerable<(string Type, long Bytes)> allocations, Func<string, string?> resolveType)
    {
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (type, bytes) in allocations)
        {
            var owner = OwnerOf(type, resolveType) ?? Shared;
            totals[owner] = totals.GetValueOrDefault(owner) + bytes;
        }

        return totals.OrderByDescending(kv => kv.Value).Select(kv => (kv.Key, kv.Value)).ToList();
    }

    private static string? OwnerOf(string type, Func<string, string?> resolveType) =>
        CandidateTypeNames(type).Select(resolveType).FirstOrDefault(o => o is not null);
}
