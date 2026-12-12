using Culprit.Core.Gc;
using Xunit;

namespace Culprit.Tests;

public class MegabytesTests
{
    [Fact]
    public void From_ConvertsBytes() => Assert.Equal(1.5, Megabytes.From(1024 * 1024 * 3 / 2));

    [Fact]
    public void PerSecond_RoundsToHundredths() => Assert.Equal(0.33, Megabytes.PerSecond(1024 * 1024, 3));
}
