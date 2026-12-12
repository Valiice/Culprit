using System.Text.Json;
using System.Text.Json.Serialization;
using Culprit.Core.Models;

namespace Culprit.Core;

public static class IncidentHistory
{
    private const int FormatVersion = 1;

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    public static string Serialize(IReadOnlyList<Incident> oldestFirst) =>
        JsonSerializer.Serialize(new HistoryFile(FormatVersion, [.. oldestFirst]), Options);

    public static IReadOnlyList<Incident> Parse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<HistoryFile>(text, Options) is { Version: FormatVersion, Incidents: { } incidents } ? incidents : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private sealed record HistoryFile(int Version, List<Incident>? Incidents);
}
