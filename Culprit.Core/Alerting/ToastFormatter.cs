using System.Globalization;
using Culprit.Core.Detection;
using Culprit.Core.Models;

namespace Culprit.Core.Alerting;

public static class ToastFormatter
{
    public static string Title(Incident incident, string? displayName) =>
        displayName ?? incident.InternalName ?? "No plugin";

    public static string Body(Incident incident, Thresholds thresholds, int suppressedSinceLast)
    {
        var body = Describe(incident, thresholds);
        return suppressedSinceLast > 0
            ? string.Format(CultureInfo.InvariantCulture, "{0}, {1} more since the last warning", body, suppressedSinceLast)
            : body;
    }

    public static string Describe(Incident incident, Thresholds thresholds)
    {
        var c = CultureInfo.InvariantCulture;
        return incident.Rule switch
        {
            IncidentRule.Stall => string.Format(c, "Froze the game for {0:0} ms {1} (limit {2:0} ms)", incident.Value, Activity(incident.Detail), incident.Limit),
            IncidentRule.Sustained => string.Format(c, "Cost {0:0.0} ms every frame on average over {1:0} s (limit {2:0} ms), a steady drag on frame rate", incident.Value, thresholds.SustainedWindowSeconds, incident.Limit),
            IncidentRule.Errors => string.Format(c, "Wrote {0:0} errors to the Dalamud log in {1:0} s", incident.Value, thresholds.ErrorWindowSeconds)
                + (LogText(incident.Detail) is { Length: > 0 } message ? ". Latest: " + message : string.Empty),
            IncidentRule.UnattributedStall => NoPlugin(incident, thresholds),
            _ => incident.Detail,
        };
    }

    private static string Activity(string source) => source switch
    {
        "Draw" => "while drawing its window",
        "Update" => "while doing its background work",
        Engine.CombinedSource => "while drawing its window and doing its background work",
        _ => "in " + source,
    };

    private static string NoPlugin(Incident incident, Thresholds thresholds)
    {
        var c = CultureInfo.InvariantCulture;
        if (incident.Detail.StartsWith(Engine.GcPauseDetailPrefix, StringComparison.Ordinal))
        {
            return string.Format(c, "Frame took {0:0} ms because .NET paused the game for {1} to clean up memory. Plugins share that memory, so no single plugin is to blame", incident.Value, incident.Detail[Engine.GcPauseDetailPrefix.Length..].Trim());
        }

        var text = string.Format(c, "Frame took {0:0} ms but no plugin went over {1:0} ms. Usually a loading screen or the game itself", incident.Value, thresholds.StallMs);
        return incident.Detail.StartsWith(Engine.PluginsDetailPrefix, StringComparison.Ordinal)
            ? text + ". Plugins used" + incident.Detail[Engine.PluginsDetailPrefix.Length..]
            : text;
    }

    private static string LogText(string message)
    {
        var text = message.TrimStart();
        while (text.Length > 0 && text[0] is '[' or '{' && text.IndexOf(text[0] == '[' ? ']' : '}') is var close and > 0)
        {
            text = text[(close + 1)..].TrimStart();
        }

        return text.TrimEnd(' ', ':');
    }
}
