namespace Culprit.Core.Attribution;

/// <summary>
/// Maps type full names to the internal name of the plugin whose assembly defines them.
/// A type name that gets added under two different internal names (as happens with shared
/// library types compiled into multiple plugins, such as ECommons) is ambiguous and resolves
/// to null rather than silently picking whichever plugin was indexed last.
/// </summary>
public sealed class TypeIndex
{
    private const int MaxNamedOwners = 3;

    private Dictionary<string, string> map = new(StringComparer.Ordinal);
    private Dictionary<string, SortedSet<string>> ambiguous = new(StringComparer.Ordinal);

    public int Count => this.map.Count;

    public void Add(string typeFullName, string internalName)
    {
        if (this.ambiguous.TryGetValue(typeFullName, out var owners))
        {
            owners.Add(internalName);
            return;
        }

        if (this.map.TryGetValue(typeFullName, out var existing))
        {
            if (existing == internalName)
            {
                return;
            }

            this.map.Remove(typeFullName);
            this.ambiguous[typeFullName] = new SortedSet<string>(StringComparer.Ordinal) { existing, internalName };
            return;
        }

        this.map[typeFullName] = internalName;
    }

    public void ReplaceWith(TypeIndex built)
    {
        this.map = built.map;
        this.ambiguous = built.ambiguous;
    }

    public void Clear()
    {
        this.map.Clear();
        this.ambiguous.Clear();
    }

    public string? ResolveType(string typeFullName) =>
        this.ambiguous.ContainsKey(typeFullName) ? null : this.map.GetValueOrDefault(typeFullName);

    public string? Owner(string typeFullName) =>
        this.ambiguous.TryGetValue(typeFullName, out var owners) ? SharedOwner(owners) : this.map.GetValueOrDefault(typeFullName);

    private static string SharedOwner(SortedSet<string> owners) =>
        owners.Count > MaxNamedOwners ? $"shared library ({owners.Count} plugins)" : string.Join(" or ", owners);

    public string? ResolveHandlerKey(string handlerKey) =>
        HandlerKeyParser.TypeName(handlerKey) is { } typeName ? this.ResolveType(typeName) : null;

    public string? OwnerOfHandlerKey(string handlerKey) =>
        HandlerKeyParser.TypeName(handlerKey) is { } typeName ? this.Owner(typeName) : null;
}
