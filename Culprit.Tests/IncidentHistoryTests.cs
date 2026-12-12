using Culprit.Core;
using Culprit.Core.Models;
using Xunit;

namespace Culprit.Tests;

public class IncidentHistoryTests
{
    private static readonly DateTime T0 = new(2026, 9, 24, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void RoundTrip_KeepsEveryField()
    {
        var notified = new Incident(T0, "A", IncidentRule.Stall, 48.5, 40, "Draw") { Notified = true };
        var quiet = new Incident(T0.AddSeconds(1), null, IncidentRule.UnattributedStall, 150, 100, "GC pause 110 ms");

        var back = IncidentHistory.Parse(IncidentHistory.Serialize([notified, quiet]));

        Assert.Equal([notified, quiet], back);
        Assert.True(back[0].Notified);
        Assert.False(back[1].Notified);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"Version\":99,\"Incidents\":[]}")]
    public void Parse_UnreadableOrNewerFile_GivesNothing(string text)
    {
        Assert.Empty(IncidentHistory.Parse(text));
    }
}
