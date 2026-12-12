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
        var path = FilePath;
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        Task.Run(() =>
        {
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(data, Options));
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception e)
            {
                Diagnostics.Error(e, "snapshot write");
            }
        });
    }

    public sealed record Probe(string Name, bool Available, string? Reason);

    public sealed record Allocation(string Owner, double MegabytesPerSecond);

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
        double GcTotalPauseMs,
        IReadOnlyList<Allocation> Allocations,
        IReadOnlyList<Allocation> SharedTypes,
        IReadOnlyList<Allocation> Threads);
}
