using System.Globalization;

namespace Culprit;

/// <summary>
/// Appends one line per interesting event to culprit-debug.log in the plugin config directory
/// while the debug checkbox is ticked: long frames with the per-plugin breakdown, every incident
/// and toast decision, every Dalamud hitch warning, and suppression changes. Meant to be handed
/// to whoever is debugging Culprit itself. Framework thread only.
/// </summary>
internal sealed class DebugTrace : IDisposable
{
    private const long MaxBytes = 50 * 1024 * 1024;

    private StreamWriter? writer;

    public static string FilePath => Path.Combine(Services.PluginInterface.GetPluginConfigDirectory(), "culprit-debug.log");

    public bool Enabled => this.writer is not null;

    /// <summary>Opens or closes the file. Returns true when this call turned tracing on.</summary>
    public bool SetEnabled(bool on)
    {
        if (on == this.Enabled)
        {
            return false;
        }

        if (!on)
        {
            this.Dispose();
            return false;
        }

        try
        {
            var info = new FileInfo(FilePath);
            if (info.Exists && info.Length > MaxBytes)
            {
                info.Delete();
            }

            // shortcut: synchronous flush per line on the framework thread; lines are only written
            // for long frames and incidents. Move to a background writer if that ever shows up as cost.
            this.writer = new StreamWriter(new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };
            return true;
        }
        catch (Exception e)
        {
            Services.Log.Warning(e, "Culprit could not open the debug trace file");
            return false;
        }
    }

    public void Write(DateTime utc, string kind, string text)
    {
        if (this.writer is not { } w)
        {
            return;
        }

        try
        {
            var stamp = utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            if (w.BaseStream.Length > MaxBytes)
            {
                w.WriteLine($"{stamp} STOP size cap reached, untick and retick the debug box to start over");
                this.Dispose();
                return;
            }

            w.WriteLine($"{stamp} {kind} {text}");
        }
        catch (Exception e)
        {
            Services.Log.Warning(e, "Culprit debug trace write failed, tracing stopped");
            this.Dispose();
        }
    }

    public void Dispose()
    {
        try
        {
            this.writer?.Dispose();
        }
        catch (IOException)
        {
        }

        this.writer = null;
    }
}
