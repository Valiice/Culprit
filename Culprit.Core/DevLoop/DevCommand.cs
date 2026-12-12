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
    DevOff,
}

public enum DevSetting
{
    Stall,
    Sustained,
    SustainedWindow,
    Errors,
    ErrorWindow,
    Frame,
    Cooldown,
    RepeatWindow,
}

public sealed record DevCommand(DevCommandKind Kind, string Argument = "", double Value = 0, DevSetting Setting = default);

public static class DevCommandParser
{
    public static readonly IReadOnlyDictionary<string, DevSetting> SettingNames = new Dictionary<string, DevSetting>(StringComparer.Ordinal)
    {
        ["stall"] = DevSetting.Stall,
        ["sustained"] = DevSetting.Sustained,
        ["sustained-window"] = DevSetting.SustainedWindow,
        ["errors"] = DevSetting.Errors,
        ["error-window"] = DevSetting.ErrorWindow,
        ["frame"] = DevSetting.Frame,
        ["cooldown"] = DevSetting.Cooldown,
        ["repeat-window"] = DevSetting.RepeatWindow,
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
            "dev" when rest.Equals("off", StringComparison.OrdinalIgnoreCase) => new DevCommand(DevCommandKind.DevOff),
            "dev" => throw new FormatException("expected: dev off"),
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

        if (!SettingNames.TryGetValue(parts[0], out var setting))
        {
            throw new FormatException($"unknown setting '{parts[0]}', known: {string.Join(", ", SettingNames.Keys)}");
        }

        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
        {
            throw new FormatException($"'{parts[1]}' is not a number");
        }

        return new DevCommand(DevCommandKind.Set, Value: value, Setting: setting);
    }

    private static DevCommand ParseTrace(string rest)
    {
        var parts = rest.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is not ["frames", "slow" or "spikes"])
        {
            throw new FormatException("expected: trace frames slow|spikes");
        }

        return new DevCommand(DevCommandKind.TraceFrames, parts[1]);
    }
}
