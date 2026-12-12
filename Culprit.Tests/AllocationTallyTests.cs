using Culprit.Core.Gc;
using Xunit;

namespace Culprit.Tests;

public class AllocationTallyTests
{
    [Fact]
    public void Top_OrdersByBytesAndCaps()
    {
        var tally = new AllocationTally();
        tally.Add("A", 100);
        tally.Add("B", 300);
        tally.Add("A", 250);
        tally.Add("C", 10);

        Assert.Equal([("A", 350L), ("B", 300L)], tally.TakeTop(2));
    }

    [Fact]
    public void TakeTop_Resets()
    {
        var tally = new AllocationTally();
        tally.Add("A", 100);
        tally.TakeTop(3);

        Assert.Empty(tally.TakeTop(3));
    }

    [Fact]
    public void Format_ShowsMegabytes() =>
        Assert.Equal("A 1.5MB, B 0.1MB", AllocationTally.Format([("A", 1_572_864L), ("B", 104_858L)]));

    [Theory]
    [InlineData(0, "AllocSmall")]
    [InlineData(1, "Induced")]
    [InlineData(4, "AllocLarge")]
    [InlineData(99, "99")]
    public void ReasonName(int reason, string name) => Assert.Equal(name, AllocationTally.ReasonName(reason));
}
