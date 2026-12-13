using Culprit.Core;

namespace Culprit;

internal static class Diagnostics
{
    private const long MaxBytes = 5 * 1024 * 1024;

    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(2);

    // Own file because dalamud.log stops at its size cap until the next game start.
    public static readonly string TracePath = Path.Combine(Services.PluginInterface.ConfigDirectory.FullName, "trace.log");

    private static TraceWriter? writer;

    public static bool Enabled { get; set; }

    public static void Start(bool enabled)
    {
        Enabled = enabled;
        writer = new TraceWriter(TracePath, MaxBytes, e => Services.Log.Warning(e, "Could not write the Culprit trace"));

        var plugin = Services.PluginInterface;
        Event($"loaded v{plugin.Manifest.AssemblyVersion} dev={plugin.IsDev}");
    }

    public static void Stop()
    {
        writer?.DisposeAsync().AsTask().Wait(FlushTimeout);
        writer = null;
    }

    public static void Event(string what)
    {
        if (Enabled)
        {
            writer?.Write($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {what}");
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
