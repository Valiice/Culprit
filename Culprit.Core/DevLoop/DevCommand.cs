using System.Globalization;

namespace Culprit.Core.DevLoop;

public enum DevCommandKind
{
    Snapshot,
    Mark,
    Set,
    Pause,
    Resume,
    Reset,
    Report,
    TraceFrames,
}

public sealed record DevCommand(DevCommandKind Kind, string Argument = "", double Value = 0);

public static class DevCommandParser
{
    public static readonly IReadOnlySet<string> SettingKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "stall", "sustained", "sustained-window", "errors", "error-window", "frame", "cooldown", "repeat-window",
    };

    public static IReadOnlyList<string> Lines(string fileText) =>
        fileText.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    public static bool IsComplete(string fileText) => fileText.EndsWith('\n');

    public static DevCommand Parse(string line)
    {
        var parts = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var word = parts.Length > 0 ? parts[0].ToLowerInvariant() : string.Empty;
        var rest = parts.Length > 1 ? parts[1].Trim() : string.Empty;

        return word switch
        {
            "snapshot" => new DevCommand(DevCommandKind.Snapshot),
            "pause" => new DevCommand(DevCommandKind.Pause),
            "resume" => new DevCommand(DevCommandKind.Resume),
            "reset" => new DevCommand(DevCommandKind.Reset),
            "report" => new DevCommand(DevCommandKind.Report),
            "mark" => new DevCommand(DevCommandKind.Mark, rest),
            "set" => ParseSet(rest),
            "trace" => ParseTrace(rest),
            _ => throw new FormatException($"unknown command '{word}'"),
        };
    }

    private static DevCommand ParseSet(string rest)
    {
        var parts = rest.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
        {
            throw new FormatException("expected: set <setting> <number>");
        }

        if (!SettingKeys.Contains(parts[0]))
        {
            throw new FormatException($"unknown setting '{parts[0]}', known: {string.Join(", ", SettingKeys)}");
        }

        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
        {
            throw new FormatException($"'{parts[1]}' is not a number");
        }

        return new DevCommand(DevCommandKind.Set, parts[0], value);
    }

    private static DevCommand ParseTrace(string rest)
    {
        var parts = rest.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is not ["frames", "all" or "long"])
        {
            throw new FormatException("expected: trace frames all|long");
        }

        return new DevCommand(DevCommandKind.TraceFrames, parts[1]);
    }
}
