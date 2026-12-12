namespace Culprit;

internal static class Diagnostics
{
    private const long MaxBytes = 5 * 1024 * 1024;

    // Own file because dalamud.log stops at its size cap until the next game start.
    public static readonly string TracePath = Path.Combine(Services.PluginInterface.ConfigDirectory.FullName, "trace.log");

    private static readonly Lock Gate = new();

    public static bool Enabled { get; set; }

    public static void Start(bool enabled)
    {
        Enabled = enabled;
        try
        {
            if (File.Exists(TracePath) && new FileInfo(TracePath).Length > MaxBytes)
            {
                File.Move(TracePath, Path.ChangeExtension(TracePath, ".old.log"), overwrite: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Services.Log.Warning(e, "Could not rotate the Culprit trace");
        }

        var plugin = Services.PluginInterface;
        Event($"loaded v{plugin.Manifest.AssemblyVersion} dev={plugin.IsDev}");
    }

    public static void Event(string what)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                File.AppendAllText(TracePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {what}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Services.Log.Warning(e, "Could not write the Culprit trace");
        }
    }

    public static void Changed(ref string last, string now)
    {
        if (now == last)
        {
            return;
        }

        last = now;
        Event(now);
    }

    public static void Error(Exception e, string where)
    {
        Services.Log.Error(e, "{Where}", where);
        Event($"error in {where}: {e}");
    }
}
