using System.Text.Json;
using Culprit.Core;
using Culprit.Core.Alerting;
using Culprit.Core.Reporting;
using Culprit.Core.Sampling;

namespace Culprit;

internal static class Snapshot
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string FilePath => Path.Combine(Services.PluginInterface.ConfigDirectory.FullName, "snapshot.json");

    public static void Write(Data data)
    {
        Task.Run(() =>
        {
            try
            {
                var temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(data, Options));
                File.Move(temp, FilePath, overwrite: true);
            }
            catch (Exception e)
            {
                Diagnostics.Error(e, "snapshot write");
            }
        });
    }

    public sealed record Probe(string Name, bool Available, string? Reason);

    public sealed record Data(
        DateTime Utc,
        string Version,
        IReadOnlyList<Probe> Probes,
        Thresholds Thresholds,
        AlertSettings Alert,
        bool Suppressed,
        bool Paused,
        MetricSummary FrameTimes,
        IReadOnlyList<ReportPluginRow> Plugins,
        IReadOnlyList<string> UnattributedHandlers,
        IReadOnlyList<string> AmbiguousHandlers,
        int GcGen2Collections,
        double GcTotalPauseMs);
}
