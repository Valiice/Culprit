using Culprit.Core.Detection;
using Xunit;

namespace Culprit.Tests;

public class FrameBaselineTests
{
    private static FrameBaseline Steady(double ms, int frames = 200)
    {
        var baseline = new FrameBaseline();
        for (var i = 0; i < frames; i++)
        {
            baseline.Add(ms);
        }

        return baseline;
    }

    [Fact]
    public void FirstFrame_SetsTheAverage() => Assert.Equal(16, Steady(16, 1).AverageMs);

    [Fact]
    public void OneSpike_BarelyMovesTheAverage()
    {
        var baseline = Steady(10);
        baseline.Add(500);

        Assert.InRange(baseline.AverageMs, 10, 11);
    }

    [Theory]
    [InlineData(25, false, true)]
    [InlineData(18, false, false)]
    [InlineData(18, true, false)]
    public void SpikesOverTheFloor_AreWorthTracing(double frameMs, bool everySlowFrame, bool expected) =>
        Assert.Equal(expected, Steady(5).IsWorthTracing(frameMs, everySlowFrame));

    [Fact]
    public void SlowButSteadyFrame_IsTracedOnlyWhenAskedForEverySlowFrame()
    {
        var baseline = Steady(30);

        Assert.False(baseline.IsWorthTracing(31, everySlowFrame: false));
        Assert.True(baseline.IsWorthTracing(31, everySlowFrame: true));
    }
}
