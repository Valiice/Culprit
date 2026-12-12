using System.Collections.Concurrent;
using System.Globalization;
using Culprit.Core.DevLoop;
using Culprit.Core.Gc;
using Dalamud.Plugin.Services;

namespace Culprit;

internal sealed class DevLoop : IDisposable
{
    private const string CommandFile = "commands.txt";
    private const int ReadAttempts = 5;
    private const int ReadRetryDelayMs = 50;
    private const int TopAllocationOwners = 15;
    private const int TracedAllocationOwners = 8;
    private const int TopSharedTypes = 5;
    private const int TopThreads = 6;
    private const double BytesPerMegabyte = 1024 * 1024;
    private static readonly TimeSpan SnapshotInterval = TimeSpan.FromSeconds(60);

    private readonly Configuration config;
    private readonly Sampler sampler;
    private readonly ReportBuilder reports;
    private readonly Roster roster;
    private readonly ConcurrentQueue<string> pending = new();
    private readonly Lock readGate = new();
    private FileSystemWatcher? watcher;
    private GcListener? gcListener;
    private DateTime nextSnapshot;
    private DateTime lastSnapshot;
    private long mainThreadId;

    public DevLoop(Configuration config, Sampler sampler, ReportBuilder reports, Roster roster)
    {
        this.config = config;
        this.sampler = sampler;
        this.reports = reports;
        this.roster = roster;
    }

    public bool Enabled => this.watcher is not null;

    public void SetEnabled(bool on)
    {
        if (on == this.Enabled)
        {
            return;
        }

        if (!on)
        {
            this.Dispose();
            Diagnostics.Event("DEV off");
            return;
        }

        var directory = Services.PluginInterface.ConfigDirectory.FullName;
        Directory.CreateDirectory(directory);
        this.watcher = new FileSystemWatcher(directory, CommandFile);
        this.watcher.Created += this.OnFileEvent;
        this.watcher.Changed += this.OnFileEvent;
        this.watcher.Renamed += this.OnFileEvent;
        this.watcher.EnableRaisingEvents = true;
        this.sampler.CollectFrameTimes = true;
        this.gcListener = new GcListener();
        Services.Framework.Update += this.OnUpdate;
        Diagnostics.Event($"DEV on, watching {Path.Combine(directory, CommandFile)}");

        // A command file written while Culprit was unloaded is picked up now, off the game thread because reads retry.
        var path = Path.Combine(directory, CommandFile);
        Task.Run(() => this.ReadCommands(path));
        this.nextSnapshot = DateTime.MinValue;
    }

    public void Dispose()
    {
        if (this.watcher is not { } w)
        {
            return;
        }

        Services.Framework.Update -= this.OnUpdate;
        this.sampler.CollectFrameTimes = false;
        this.gcListener?.Dispose();
        this.gcListener = null;
        w.EnableRaisingEvents = false;
        w.Created -= this.OnFileEvent;
        w.Changed -= this.OnFileEvent;
        w.Renamed -= this.OnFileEvent;
        w.Dispose();
        this.watcher = null;
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e) => this.ReadCommands(e.FullPath);

    private void ReadCommands(string path)
    {
        // The watcher and the startup read can overlap; one reader at a time keeps a command from running twice.
        lock (this.readGate)
        {
            this.ReadCommandsLocked(path);
        }
    }

    private void ReadCommandsLocked(string path)
    {
        for (var attempt = 1; attempt <= ReadAttempts; attempt++)
        {
            try
            {
                var text = File.ReadAllText(path);

                // Writers can still be mid-write when Created fires; a complete file ends with a newline.
                if (!DevCommandParser.IsComplete(text) && attempt < ReadAttempts)
                {
                    Thread.Sleep(ReadRetryDelayMs);
                    continue;
                }

                File.Delete(path);
                foreach (var line in DevCommandParser.Lines(text))
                {
                    this.pending.Enqueue(line);
                }

                return;
            }
            catch (FileNotFoundException)
            {
                return;
            }
            catch (IOException) when (attempt < ReadAttempts)
            {
                Thread.Sleep(ReadRetryDelayMs);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Diagnostics.Event($"CMD error read: {e.Message}");
                return;
            }
        }
    }

    private void OnUpdate(IFramework framework)
    {
        this.mainThreadId = ThreadNames.CurrentId;
        while (this.pending.TryDequeue(out var line))
        {
            try
            {
                var result = this.Apply(DevCommandParser.Parse(line));
                Diagnostics.Event(result.Length == 0 ? $"CMD ok {line}" : $"CMD ok {line} -> {result}");
            }
            catch (Exception e)
            {
                Diagnostics.Event($"CMD error {line}: {e.Message}");
            }
        }

        var now = DateTime.UtcNow;
        if (now >= this.nextSnapshot)
        {
            this.nextSnapshot = now + SnapshotInterval;
            this.WriteSnapshot(now);
        }
    }

    private string Apply(DevCommand command)
    {
        switch (command.Kind)
        {
            case DevCommandKind.Snapshot:
                this.nextSnapshot = DateTime.UtcNow + SnapshotInterval;
                this.WriteSnapshot(DateTime.UtcNow);
                return Snapshot.FilePath;
            case DevCommandKind.Mark:
                Diagnostics.Event($"MARK {command.Argument}");
                return string.Empty;
            case DevCommandKind.Set:
                return this.Set(command.Argument, command.Value);
            case DevCommandKind.Pause:
                this.sampler.Paused = true;
                return string.Empty;
            case DevCommandKind.Resume:
                this.sampler.Paused = false;
                return string.Empty;
            case DevCommandKind.Reset:
                this.sampler.Reset();
                return string.Empty;
            case DevCommandKind.Report:
                return this.reports.Save();
            case DevCommandKind.TraceFrames:
                this.sampler.TraceAllFrames = command.Argument == "all";
                return string.Empty;
            default:
                throw new InvalidOperationException($"no handler for {command.Kind}");
        }
    }

    private string Set(string key, double value)
    {
        var c = this.config;
        switch (key)
        {
            case "stall": c.StallMs = value; break;
            case "sustained": c.SustainedMs = value; break;
            case "sustained-window": c.SustainedWindowSeconds = value; break;
            case "errors": c.ErrorCount = (int)Math.Round(value); break;
            case "error-window": c.ErrorWindowSeconds = value; break;
            case "frame": c.UnattributedMs = value; break;
            case "cooldown": c.CooldownMinutes = value; break;
            case "repeat-window": c.RepeatWindowMinutes = value; break;
            default: throw new InvalidOperationException($"no setting {key}");
        }

        c.Clamp();
        c.Save();
        this.sampler.ApplyConfig();
        return string.Create(CultureInfo.InvariantCulture, $"{this.sampler.Engine.Thresholds} {this.sampler.Policy.Settings}");
    }

    private void WriteSnapshot(DateTime now)
    {
        var (allocations, sharedTypes, threads) = this.AllocationsSinceLastSnapshot(now);
        var s = this.sampler;
        Snapshot.Write(new Snapshot.Data(
            now,
            typeof(DevLoop).Assembly.GetName().Version?.ToString() ?? "?",
            s.ProbeStatuses.Select(p => new Snapshot.Probe(p.Name, p.Available, p.Reason)).ToList(),
            s.Engine.Thresholds,
            s.Policy.Settings,
            s.Engine.Suppressed,
            s.Paused,
            s.FrameTimes.SummarizeAndReset(),
            this.reports.Rows(),
            s.UnattributedHandlers.Order(StringComparer.Ordinal).ToList(),
            this.roster.HandlerMap.AmbiguousKeys.Order(StringComparer.Ordinal).ToList(),
            s.GcGen2Collections,
            s.GcTotalPauseMs,
            allocations,
            sharedTypes,
            threads));
    }

    private (IReadOnlyList<Snapshot.Allocation> Owners, IReadOnlyList<Snapshot.Allocation> SharedTypes, IReadOnlyList<Snapshot.Allocation> Threads) AllocationsSinceLastSnapshot(DateTime now)
    {
        var seconds = (now - this.lastSnapshot).TotalSeconds;
        this.lastSnapshot = now;
        if (this.gcListener is not { } listener || seconds <= 0 || seconds > SnapshotInterval.TotalSeconds * 2)
        {
            this.gcListener?.TakeWindow();
            return ([], [], []);
        }

        var (window, threadBytes) = listener.TakeWindow();
        var owners = AllocationAttribution.ByOwner(window, this.roster.TypeIndex.Owner)
            .Take(TopAllocationOwners)
            .Select(o => new Snapshot.Allocation(o.Owner, Rate(o.Bytes, seconds)))
            .ToList();
        var shared = AllocationAttribution.TopShared(window, this.roster.TypeIndex.Owner, TopSharedTypes)
            .Select(t => new Snapshot.Allocation(t.Type, Rate(t.Bytes, seconds)))
            .ToList();
        var threads = threadBytes
            .OrderByDescending(t => t.Bytes)
            .Take(TopThreads)
            .Select(t => new Snapshot.Allocation(ThreadLabel.Of(t.Thread, this.mainThreadId, ThreadNames.Describe(t.Thread)), Rate(t.Bytes, seconds)))
            .ToList();
        Diagnostics.Event($"ALLOC {Format(seconds, "0")}s MB/s [{Join(owners.Take(TracedAllocationOwners))}] shared=[{Join(shared)}] threads=[{Join(threads)}]");
        return (owners, shared, threads);
    }

    private static double Rate(long bytes, double seconds) => Math.Round(bytes / BytesPerMegabyte / seconds, 2);

    private static string Format(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    private static string Join(IEnumerable<Snapshot.Allocation> allocations) =>
        string.Join(", ", allocations.Select(a => $"{a.Owner} {Format(a.MegabytesPerSecond, "0.0")}"));
}
