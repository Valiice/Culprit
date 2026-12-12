using System.Globalization;
using Culprit.Core.DevLoop;

namespace Culprit;

internal sealed class DevLoop : IDisposable
{
    private static readonly TimeSpan SnapshotInterval = TimeSpan.FromSeconds(60);

    private readonly Configuration config;
    private readonly Sampler sampler;
    private readonly ReportBuilder reports;
    private readonly Roster roster;
    private CommandFile? commandFile;
    private AllocationReport? allocations;
    private CancellationTokenSource? snapshotTimer;

    public DevLoop(Configuration config, Sampler sampler, ReportBuilder reports, Roster roster)
    {
        this.config = config;
        this.sampler = sampler;
        this.reports = reports;
        this.roster = roster;
    }

    public bool Enabled => this.commandFile is not null;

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

        this.sampler.CollectFrameTimes = true;
        this.allocations = new AllocationReport(this.roster.TypeIndex);
        this.commandFile = new CommandFile(Services.PluginInterface.ConfigDirectory.FullName, this.OnCommands);
        Diagnostics.Event($"DEV on, watching {this.commandFile.Path}");
        this.ScheduleSnapshot(TimeSpan.Zero);
    }

    public void Dispose()
    {
        if (this.commandFile is not { } file)
        {
            return;
        }

        this.snapshotTimer?.Cancel();
        this.snapshotTimer?.Dispose();
        this.snapshotTimer = null;
        file.Dispose();
        this.commandFile = null;
        this.allocations?.Dispose();
        this.allocations = null;
        this.sampler.CollectFrameTimes = false;
    }

    private void OnCommands(IReadOnlyList<string> lines) => Services.Framework.RunOnFrameworkThread(() =>
    {
        foreach (var line in lines)
        {
            if (this.commandFile is null)
            {
                return;
            }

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
    });

    private void ScheduleSnapshot(TimeSpan delay)
    {
        this.snapshotTimer?.Cancel();
        this.snapshotTimer?.Dispose();
        this.snapshotTimer = new CancellationTokenSource();
        Services.Framework.RunOnTick(this.OnSnapshotDue, delay, cancellationToken: this.snapshotTimer.Token);
    }

    private void OnSnapshotDue()
    {
        if (!this.Enabled)
        {
            return;
        }

        this.ScheduleSnapshot(SnapshotInterval);
        this.WriteSnapshot();
    }

    private string Apply(DevCommand command)
    {
        switch (command.Kind)
        {
            case DevCommandKind.Snapshot:
                this.ScheduleSnapshot(SnapshotInterval);
                this.WriteSnapshot();
                return Snapshot.FilePath;
            case DevCommandKind.Mark:
                Diagnostics.Event($"MARK {command.Argument}");
                return string.Empty;
            case DevCommandKind.Set:
                return this.Set(command.Setting, command.Value);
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
            case DevCommandKind.DevOff:
                this.config.DeveloperMode = false;
                this.config.Save();
                this.SetEnabled(false);
                this.sampler.ApplyConfig();
                return string.Empty;
            case DevCommandKind.TraceFrames:
                this.sampler.TraceSlowFrames = command.Argument == "slow";
                return string.Empty;
            default:
                throw new InvalidOperationException($"no handler for {command.Kind}");
        }
    }

    private string Set(DevSetting setting, double value)
    {
        var c = this.config;
        switch (setting)
        {
            case DevSetting.Stall: c.StallMs = value; break;
            case DevSetting.Sustained: c.SustainedMs = value; break;
            case DevSetting.SustainedWindow: c.SustainedWindowSeconds = value; break;
            case DevSetting.Errors: c.ErrorCount = (int)Math.Round(value); break;
            case DevSetting.ErrorWindow: c.ErrorWindowSeconds = value; break;
            case DevSetting.Frame: c.UnattributedMs = value; break;
            case DevSetting.Cooldown: c.CooldownMinutes = value; break;
            case DevSetting.RepeatWindow: c.RepeatWindowMinutes = value; break;
            default: throw new InvalidOperationException($"no handler for {setting}");
        }

        c.Clamp();
        c.Save();
        this.sampler.ApplyConfig();
        return string.Create(CultureInfo.InvariantCulture, $"{this.sampler.Engine.Thresholds} {this.sampler.Policy.Settings}");
    }

    private void WriteSnapshot()
    {
        var now = DateTime.UtcNow;
        var allocated = this.allocations?.TakeWindow(now, SnapshotInterval * 2) ?? new AllocationReport.Rates([], [], []);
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
            allocated.Owners,
            allocated.SharedTypes,
            allocated.Threads));
    }
}
