using Culprit.Core.Sampling;
using Xunit;

namespace Culprit.Tests;

public class MetricWindowTests
{
    [Fact]
    public void Empty_IsDefault() => Assert.Equal(default, new MetricWindow(4).SummarizeAndReset());

    [Fact]
    public void Summarizes()
    {
        var w = new MetricWindow(100);
        for (var i = 1; i <= 100; i++)
        {
            w.Add(i);
        }

        Assert.Equal(new MetricSummary(100, 50.5, 50, 95, 100), w.SummarizeAndReset());
    }

    [Fact]
    public void DropsBeyondCapacity()
    {
        var w = new MetricWindow(2);
        w.Add(1);
        w.Add(2);
        w.Add(99);

        Assert.Equal(2, w.SummarizeAndReset().Max);
    }

    [Fact]
    public void ResetsAfterSummary()
    {
        var w = new MetricWindow(2);
        w.Add(5);
        w.SummarizeAndReset();

        Assert.Equal(0, w.SummarizeAndReset().Frames);
    }
}
