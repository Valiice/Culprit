using Culprit.Core.Gc;
using Xunit;

namespace Culprit.Tests;

public class AllocationAttributionTests
{
    private static readonly Dictionary<string, string> Owners = new()
    {
        ["Penumbra.GameData.Actors.ActorIdentifier"] = "Penumbra",
        ["RainbowMage.OverlayPlugin.MemoryProcessors.Combatant.EffectEntry"] = "IINACT",
    };

    private static string? Resolve(string type) => Owners.GetValueOrDefault(type);

    [Fact]
    public void CandidateTypeNames_SplitsGenericArguments() =>
        Assert.Equal(
            ["System.Func`2[Penumbra.GameData.Actors.ActorIdentifier,System.Boolean]", "System.Func`2", "Penumbra.GameData.Actors.ActorIdentifier", "System.Boolean"],
            AllocationAttribution.CandidateTypeNames("System.Func`2[Penumbra.GameData.Actors.ActorIdentifier,System.Boolean]"));

    [Fact]
    public void CandidateTypeNames_DropsArrayAndAssemblyParts() =>
        Assert.Equal(
            ["Foo.Bar[], Baz.Qux", "Foo.Bar", "Baz.Qux"],
            AllocationAttribution.CandidateTypeNames("Foo.Bar[], Baz.Qux"));

    [Fact]
    public void ByOwner_ResolvesGenericArgumentAndGroupsTheRest()
    {
        var result = AllocationAttribution.ByOwner(
            [
                ("System.Func`2[Penumbra.GameData.Actors.ActorIdentifier,System.Boolean]", 300L),
                ("RainbowMage.OverlayPlugin.MemoryProcessors.Combatant.EffectEntry", 200L),
                ("System.String", 500L),
                ("MoreEventInfo", 50L),
            ],
            Resolve);

        Assert.Equal([(AllocationAttribution.Shared, 550L), ("Penumbra", 300L), ("IINACT", 200L)], result);
    }

    [Fact]
    public void TopShared_ListsUnresolvedTypesBySize()
    {
        var result = AllocationAttribution.TopShared(
            [("System.String", 500L), ("Moodles.Status", 400L), ("System.Byte[]", 700L), ("X", 1L)],
            t => t == "Moodles.Status" ? "Moodles" : null,
            2);

        Assert.Equal([("System.Byte[]", 700L), ("System.String", 500L)], result);
    }
}
