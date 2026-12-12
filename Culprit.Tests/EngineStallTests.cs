using Culprit.Core;
using Culprit.Core.Detection;
using Culprit.Core.Models;
using Xunit;

namespace Culprit.Tests;

public class EngineStallTests
{
    private static readonly DateTime T0 = new(2026, 9, 24, 12, 0, 0, DateTimeKind.Utc);

    private static FrameSample Frame(double frameMs, params PluginTiming[] plugins) =>
        new(T0, frameMs, plugins, 0);

    [Fact]
    public void LongFrameInTheBackground_IsNotAnIncident()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        Assert.Empty(engine.Process(new FrameSample(T0, 250, [new PluginTiming("A", 0.4, 0)], 0, Focused: false)));
    }

    [Fact]
    public void GcFrameInTheBackground_IsNotAnIncident()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        Assert.Empty(engine.Process(new FrameSample(T0, 250, [new PluginTiming("A", 0.4, 0)], 200, Focused: false)));
    }

    [Fact]
    public void PluginStallInTheBackground_IsStillThatPlugins()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        var incident = Assert.Single(engine.Process(new FrameSample(T0, 250, [new PluginTiming("A", 200, 0)], 0, Focused: false)));
        Assert.Equal("A", incident.InternalName);
    }

    [Fact]
    public void QuietFrames_ShareOneEmptyResult()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        var first = engine.Process(Frame(5, new PluginTiming("Calm", 1, 1)));
        var second = engine.Process(Frame(5, new PluginTiming("Calm", 1, 1)));

        Assert.Empty(first);
        Assert.Same(first, second);
    }

    [Fact]
    public void DrawAboveStallMs_ProducesStallIncident()
    {
        var engine = new Engine(new Thresholds(StallMs: 20), "Culprit");

        var incidents = engine.Process(Frame(30, new PluginTiming("Heavy", 25, 0)));

        var i = Assert.Single(incidents);
        Assert.Equal("Heavy", i.InternalName);
        Assert.Equal(IncidentRule.Stall, i.Rule);
        Assert.Equal(25, i.Value);
        Assert.Equal(20, i.Limit);
        Assert.Equal("Draw", i.Detail);
    }

    [Fact]
    public void UpdateAboveStallMs_ProducesStallIncidentWithUpdateDetail()
    {
        var engine = new Engine(new Thresholds(StallMs: 20), "Culprit");

        var incidents = engine.Process(Frame(30, new PluginTiming("Heavy", 0, 21)));

        var i = Assert.Single(incidents);
        Assert.Equal(IncidentRule.Stall, i.Rule);
        Assert.Equal("Update", i.Detail);
    }

    [Fact]
    public void ExactlyStallMs_IsNotAStall()
    {
        var engine = new Engine(new Thresholds(StallMs: 20), "Culprit");

        var incidents = engine.Process(Frame(10, new PluginTiming("Fine", 20, 0)));

        Assert.Empty(incidents);
    }

    [Fact]
    public void DrawAndUpdateBothOver_ProduceTwoIncidents()
    {
        var engine = new Engine(new Thresholds(StallMs: 20), "Culprit");

        var incidents = engine.Process(Frame(60, new PluginTiming("Heavy", 25, 25)));

        Assert.Equal(2, incidents.Count);
    }

    [Fact]
    public void LongFrameWithNoPluginStall_IsUnattributed()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        var incidents = engine.Process(Frame(150, new PluginTiming("Fine", 1, 1)));

        var i = Assert.Single(incidents);
        Assert.Null(i.InternalName);
        Assert.Equal(IncidentRule.UnattributedStall, i.Rule);
        Assert.Equal(150, i.Value);
        Assert.Equal(100, i.Limit);
    }

    [Fact]
    public void LongFrameWithNoPluginStall_NamesTopContributorsAndSkipsIgnored()
    {
        var engine = new Engine(new Thresholds(), "Culprit");
        engine.Ignored.Add("Hidden");

        var incidents = engine.Process(Frame(
            150,
            new PluginTiming("A", 10, 20),
            new PluginTiming("B", 0, 20),
            new PluginTiming("C", 12, 0),
            new PluginTiming("D", 5, 0),
            new PluginTiming("Hidden", 39, 0)));

        Assert.Equal("Plugins 67 ms: A 30, B 20, C 12", Assert.Single(incidents).Detail);
    }

    [Fact]
    public void LongFrameWithOnlySmallCosts_DropsTheEmptyList()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        var incidents = engine.Process(Frame(150, new PluginTiming("A", 0.4, 0), new PluginTiming("B", 0.3, 0), new PluginTiming("C", 0.2, 0)));

        Assert.Equal("Plugins 1 ms, none over 0.5 ms", Assert.Single(incidents).Detail);
    }

    [Fact]
    public void LongFrameWithNothingMeasured_KeepsFrameDetail()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        Assert.Equal("Frame", Assert.Single(engine.Process(Frame(150))).Detail);
    }

    [Fact]
    public void LongFrameWithAPluginStall_IsNotAlsoUnattributed()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        var incidents = engine.Process(Frame(150, new PluginTiming("Heavy", 120, 0)));

        var i = Assert.Single(incidents);
        Assert.Equal(IncidentRule.Stall, i.Rule);
    }

    [Fact]
    public void FrameExactlyUnattributedMs_IsNotUnattributed()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        Assert.Empty(engine.Process(Frame(100)));
    }

    [Fact]
    public void SelfIsAlwaysIgnored()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        var incidents = engine.Process(Frame(10, new PluginTiming("Culprit", 500, 500)));

        Assert.Empty(incidents);
        Assert.True(engine.IsIgnored("Culprit"));
    }

    [Fact]
    public void Snapshot_TracksLastAndLongest()
    {
        var engine = new Engine(new Thresholds(), "Culprit");
        engine.Process(Frame(10, new PluginTiming("P", 5, 2)));
        engine.Process(Frame(10, new PluginTiming("P", 3, 4)));

        var w = engine.Snapshot("P")!;

        Assert.Equal(3, w.LastDrawMs);
        Assert.Equal(4, w.LastUpdateMs);
        Assert.Equal(5, w.LongestDrawMs);
        Assert.Equal(4, w.LongestUpdateMs);
        Assert.Contains("P", engine.KnownPlugins);
    }

    [Fact]
    public void ThresholdsCanChangeAtRuntime()
    {
        var engine = new Engine(new Thresholds(), "Culprit");
        engine.Thresholds = new Thresholds(StallMs: 50);

        Assert.Empty(engine.Process(Frame(10, new PluginTiming("P", 30, 0))));
    }

    [Fact]
    public void RepeatedStall_IsCoalescedWithinOneSecond()
    {
        var engine = new Engine(new Thresholds(StallMs: 20), "Culprit");

        var incidents = new List<Incident>();
        for (var i = 0; i < 3; i++)
        {
            var ts = T0.AddMilliseconds(i * 16);
            incidents.AddRange(engine.Process(new FrameSample(ts, 30, [new PluginTiming("Heavy", 30, 0)], 0)));
        }

        Assert.Single(incidents, i => i.Rule == IncidentRule.Stall);
    }

    [Fact]
    public void StallAfterOneSecond_FiresAgain()
    {
        var engine = new Engine(new Thresholds(StallMs: 20), "Culprit");

        var incidents = new List<Incident>();
        for (var i = 0; i < 3; i++)
        {
            var ts = T0.AddMilliseconds(i * 16);
            incidents.AddRange(engine.Process(new FrameSample(ts, 30, [new PluginTiming("Heavy", 30, 0)], 0)));
        }

        incidents.AddRange(engine.Process(new FrameSample(T0.AddSeconds(1.1), 30, [new PluginTiming("Heavy", 30, 0)], 0)));

        Assert.Equal(2, incidents.Count(i => i.Rule == IncidentRule.Stall));
    }

    [Fact]
    public void BiggerStallInTheSameSecond_IsRecordedToo()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        engine.Process(new FrameSample(T0, 60, [new PluginTiming("A", 56, 0)], 0));
        var incident = Assert.Single(engine.Process(new FrameSample(T0.AddMilliseconds(240), 240, [new PluginTiming("A", 234, 0)], 0)));

        Assert.Equal(234, incident.Value);
    }

    [Fact]
    public void SmallerStallInTheSameSecond_StaysPartOfTheBurst()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        engine.Process(new FrameSample(T0, 240, [new PluginTiming("A", 234, 0)], 0));

        Assert.Empty(engine.Process(new FrameSample(T0.AddMilliseconds(240), 60, [new PluginTiming("A", 56, 0)], 0)));
    }

    [Fact]
    public void DrawAndUpdateTogetherOverTheLimit_IsAStall()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        var incident = Assert.Single(engine.Process(Frame(106.6, new PluginTiming("A", 21.8, 27.7))));

        Assert.Equal(IncidentRule.Stall, incident.Rule);
        Assert.Equal("A", incident.InternalName);
        Assert.Equal(49.5, incident.Value, 1);
        Assert.Equal("Draw+Update", incident.Detail);
    }

    [Fact]
    public void DrawOverTheLimit_IsNotAlsoCountedAsCombined()
    {
        var engine = new Engine(new Thresholds(), "Culprit");

        var incident = Assert.Single(engine.Process(Frame(80, new PluginTiming("A", 50, 10))));

        Assert.Equal("Draw", incident.Detail);
    }
}
