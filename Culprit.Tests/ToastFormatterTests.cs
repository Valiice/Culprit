using Culprit.Core;
using Culprit.Core.Alerting;
using Culprit.Core.Models;
using Xunit;

namespace Culprit.Tests;

public class ToastFormatterTests
{
    private static readonly DateTime T0 = new(2026, 9, 24, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Thresholds T = new();

    [Fact]
    public void Title_UsesDisplayNameOrFallback()
    {
        var i = new Incident(T0, "PlatePeek", IncidentRule.Stall, 48, 20, "Draw");

        Assert.Equal("Plate Peek", ToastFormatter.Title(i, "Plate Peek"));
        Assert.Equal("PlatePeek", ToastFormatter.Title(i, null));
        Assert.Equal("No plugin", ToastFormatter.Title(i with { InternalName = null }, null));
    }

    [Fact]
    public void Body_StallWhileDrawing()
    {
        var i = new Incident(T0, "P", IncidentRule.Stall, 48.4, 20, "Draw");

        Assert.Equal("Froze the game for 48 ms while drawing its window (limit 20 ms)", ToastFormatter.Body(i, T, 0));
    }

    [Fact]
    public void Body_StallDuringBackgroundWork()
    {
        var i = new Incident(T0, "P", IncidentRule.Stall, 48.4, 20, "Update");

        Assert.Equal("Froze the game for 48 ms while doing its background work (limit 20 ms)", ToastFormatter.Body(i, T, 0));
    }

    [Fact]
    public void Body_StallAcrossDrawAndUpdate()
    {
        var i = new Incident(T0, "P", IncidentRule.Stall, 49.5, 40, "Draw+Update");

        Assert.Equal("Froze the game for 50 ms while drawing its window and doing its background work (limit 40 ms)", ToastFormatter.Body(i, T, 0));
    }

    [Fact]
    public void Body_Sustained()
    {
        var i = new Incident(T0, "P", IncidentRule.Sustained, 4.12, 3, "5 s window");

        Assert.Equal("Cost 4.1 ms every frame on average over 5 s (limit 3 ms), a steady drag on frame rate", ToastFormatter.Body(i, T, 0));
    }

    [Fact]
    public void Body_ErrorsQuoteTheLatestMessageWithoutLogTags()
    {
        var i = new Incident(T0, "P", IncidentRule.Errors, 5, 5, "[AllaganMarket] [SaleTr...ervice]{4} Item has been switched, AM does not know about this.: ");

        Assert.Equal("Wrote 5 errors to the Dalamud log in 60 s. Latest: Item has been switched, AM does not know about this.", ToastFormatter.Body(i, T, 0));
    }

    [Fact]
    public void Body_ErrorsWithoutMessage()
    {
        var i = new Incident(T0, "P", IncidentRule.Errors, 7, 5, "");

        Assert.Equal("Wrote 7 errors to the Dalamud log in 60 s", ToastFormatter.Body(i, T, 0));
    }

    [Fact]
    public void Body_NoPlugin()
    {
        var i = new Incident(T0, null, IncidentRule.UnattributedStall, 150.7, 100, "Frame");

        Assert.Equal("Frame took 151 ms but no plugin went over 20 ms. Usually a loading screen or the game itself", ToastFormatter.Body(i, new Thresholds(StallMs: 20), 0));
    }

    [Fact]
    public void Body_NoPluginWithContributors()
    {
        var i = new Incident(T0, null, IncidentRule.UnattributedStall, 150.7, 100, "Plugins 67 ms: A 30, B 20, C 12");

        Assert.Equal("Frame took 151 ms but no plugin went over 20 ms. Usually a loading screen or the game itself. Plugins used 67 ms: A 30, B 20, C 12", ToastFormatter.Body(i, new Thresholds(StallMs: 20), 0));
    }

    [Fact]
    public void Body_MemoryCleanup()
    {
        var i = new Incident(T0, null, IncidentRule.UnattributedStall, 150.7, 100, "GC pause 110 ms");

        Assert.Equal("Frame took 151 ms because .NET paused the game for 110 ms to clean up memory. Plugins share that memory, so no single plugin is to blame", ToastFormatter.Body(i, T, 0));
    }

    [Fact]
    public void Body_AppendsSuppressedCount()
    {
        var i = new Incident(T0, "P", IncidentRule.Stall, 48, 20, "Update");

        Assert.Equal("Froze the game for 48 ms while doing its background work (limit 20 ms), 12 more since the last warning", ToastFormatter.Body(i, T, 12));
    }
}
