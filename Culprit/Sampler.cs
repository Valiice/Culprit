using System.Diagnostics;
using System.Globalization;
using Culprit.Core;
using Culprit.Core.Alerting;
using Culprit.Core.Attribution;
using Culprit.Core.Detection;
using Culprit.Core.Gc;
using Culprit.Core.Models;
using Culprit.Core.Sampling;
using Culprit.Probes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Config;
using Dalamud.Plugin.Services;

namespace Culprit;

/// <summary>
/// Runs once per framework tick: rebuilds the roster if it went dirty, decides suppression,
/// reads every available probe, feeds the engine, stores incidents, asks the alert policy, and
/// shows toasts. Everything here is on the framework thread except LogProbe's enqueue side.
/// Suppression is blocked while zoning or in a cutscene, for 5 seconds after that clears, and
/// for 5 seconds after any plugin loads or unloads.
/// </summary>
internal sealed class Sampler : IDisposable
{
    private const int MaxUnattributedHandlers = 200;
    private const int TracedPlugins = 8;
    private const int TracedUnresolvedHandlers = 5;
    private const double SlowSelfMs = 2;
    private const int MaxFrameTimes = 16384;

    private static readonly ConditionFlag[] SuppressingFlags =
    [
        ConditionFlag.BetweenAreas,
        ConditionFlag.BetweenAreas51,
        ConditionFlag.OccupiedInCutSceneEvent,
        ConditionFlag.WatchingCutscene,
        ConditionFlag.WatchingCutscene78,
    ];

    private readonly Configuration config;
    private readonly Roster roster;
    private readonly DrawStatsProbe drawProbe;
    private readonly UpdateStatsProbe updateProbe;
    private readonly LogProbe logProbe;
    private readonly FrameProbe frameProbe = new();
    private readonly SuppressionTracker suppression = new(TimeSpan.FromSeconds(5));
    private readonly Notifier notifier;
    private readonly Dictionary<string, (double Draw, double Update)> frameTimings = new(StringComparer.Ordinal);
    private readonly HashSet<string> unattributedHandlers = new(StringComparer.Ordinal);
    private readonly List<(string Key, double Ms)> unresolvedTimings = [];
    private readonly List<PluginTiming> pluginTimings = [];
    private readonly FrameBaseline frameBaseline = new();
    private double lastTickMs;
    private double rosterRebuildMs;
    private double handlerMapMs;
    private bool lastSuppressed;
    private bool traceWasOn;
    private bool limiterDirty = true;

    public Sampler(Configuration config, Roster roster, DrawStatsProbe drawProbe, UpdateStatsProbe updateProbe, LogProbe logProbe, Notifier notifier)
    {
        this.config = config;
        this.roster = roster;
        this.drawProbe = drawProbe;
        this.updateProbe = updateProbe;
        this.logProbe = logProbe;
        this.notifier = notifier;

        this.Engine = new Engine(config.ToThresholds());
        this.Policy = new AlertPolicy(config.ToAlertSettings());
        this.ApplyConfig();

        this.drawProbe.Refresh();

        // Culprit's own first ticks run cold, so its own load counts as a plugin change.
        this.suppression.MarkPluginChange(DateTime.UtcNow);
        Services.GameConfig.SystemChanged += this.OnSystemConfigChanged;
        Services.Framework.Update += this.OnUpdate;
    }

    public Engine Engine { get; }

    public IncidentStore Store { get; } = new();

    public AlertPolicy Policy { get; }

    public IReadOnlyList<ProbeStatus> ProbeStatuses =>
        [this.frameProbe.Status, this.drawProbe.Status, this.updateProbe.Status, this.logProbe.Status, this.roster.AttributionStatus, this.roster.HandlerMapStatus];

    /// <summary>
    /// Excludes the handler map: when it fails, update-handler attribution still works through
    /// the type index, just without exact coverage for statics, lambdas, and shared libraries.
    /// </summary>
    public bool ReducedMode => this.ProbeStatuses.Any(s => !s.Available && s.Name != Roster.HandlerMapProbeName);

    /// <summary>Update-handler keys that could not be attributed to a plugin, capped at 200.</summary>
    public IReadOnlyCollection<string> UnattributedHandlers => this.unattributedHandlers;

    /// <summary>Number of generation-2 GC collections since the process started.</summary>
    public int GcGen2Collections => this.frameProbe.Gen2Collections;

    /// <summary>Total milliseconds of GC pause since the process started.</summary>
    public double GcTotalPauseMs => this.frameProbe.TotalPauseMs;

    /// <summary>Short warnings for probes whose Dalamud-side tracking switch is currently off.</summary>
    public IReadOnlyList<string> TrackingWarnings
    {
        get
        {
            var warnings = new List<string>();
            if (!this.drawProbe.TrackingEnabled)
            {
                warnings.Add("Draw time tracking is off in /xlstats");
            }

            if (!this.updateProbe.TrackingEnabled)
            {
                warnings.Add("Framework update tracking is off in /xlstats");
            }

            return warnings;
        }
    }

    public bool TraceSlowFrames { get; set; }

    public bool CollectFrameTimes { get; set; }

    public MetricWindow FrameTimes { get; } = new(MaxFrameTimes);

    public bool Paused
    {
        get => this.Engine.Paused;
        set => this.Engine.Paused = value;
    }

    /// <summary>Re-reads thresholds, cooldown, mute and ignore list from the configuration.</summary>
    public void ApplyConfig()
    {
        this.Engine.Thresholds = this.config.ToThresholds();
        this.Policy.Settings = this.config.ToAlertSettings();
        this.Engine.Ignored.Clear();
        foreach (var name in this.config.IgnoredPlugins)
        {
            this.Engine.Ignored.Add(name);
        }

        var traceOn = this.config.DebugTrace || this.config.DeveloperMode;
        Diagnostics.Enabled = traceOn;
        if (traceOn && !this.traceWasOn)
        {
            var probes = string.Join(", ", this.ProbeStatuses.Select(s => s.Available ? s.Name : $"{s.Name} FAILED ({s.Reason})"));
            Diagnostics.Event($"START Culprit {typeof(Sampler).Assembly.GetName().Version} {this.Engine.Thresholds} {this.Policy.Settings} ignored=[{string.Join(", ", this.Engine.Ignored)}] probes=[{probes}]");
        }

        this.traceWasOn = traceOn;
    }

    public void Reset()
    {
        this.Engine.Reset();
        this.Store.Reset();
        this.Policy.Reset();
        this.unattributedHandlers.Clear();
    }

    public void Dispose()
    {
        Services.Framework.Update -= this.OnUpdate;
        Services.GameConfig.SystemChanged -= this.OnSystemConfigChanged;
    }

    private void OnUpdate(IFramework framework)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            this.Tick();
        }
        catch (Exception e)
        {
            Services.Log.Error(e, "Culprit sampler tick failed");
        }

        this.lastTickMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (this.lastTickMs >= SlowSelfMs && Diagnostics.Enabled)
        {
            Diagnostics.Event(string.Format(CultureInfo.InvariantCulture, "SELF {0:0.0}ms rosterRebuild={1:0.0} handlerMap={2:0.0}", this.lastTickMs, this.rosterRebuildMs, this.handlerMapMs));
        }
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        var frame = this.frameProbe.Tick();
        this.rosterRebuildMs = 0;
        this.handlerMapMs = 0;

        if (this.roster.ConsumeDirty())
        {
            var rebuildStarted = Stopwatch.GetTimestamp();
            this.suppression.MarkPluginChange(now);
            this.roster.Rebuild();
            this.drawProbe.Refresh();
            this.rosterRebuildMs = Stopwatch.GetElapsedTime(rebuildStarted).TotalMilliseconds;
        }

        this.roster.AdoptBuiltIndex();

        if (this.roster.ShouldRefreshHandlerMap(now))
        {
            var mapStarted = Stopwatch.GetTimestamp();
            this.roster.RefreshHandlerMap();
            this.handlerMapMs = Stopwatch.GetElapsedTime(mapStarted).TotalMilliseconds;
        }

        var blocked = SuppressingFlags.Any(f => Services.Condition[f]);
        this.Engine.Suppressed = this.suppression.Evaluate(blocked, now);
        if (this.Engine.Suppressed != this.lastSuppressed)
        {
            this.lastSuppressed = this.Engine.Suppressed;
            Diagnostics.Event($"SUPPRESS {(this.Engine.Suppressed ? "on" : "off")} zoningOrCutscene={blocked}");
        }

        if (this.limiterDirty && Diagnostics.Enabled)
        {
            this.limiterDirty = false;
            this.TraceLimiter();
        }

        this.DrainErrors();
        this.DrainHitches();

        if (frame.FrameMs is null)
        {
            return;
        }

        this.frameTimings.Clear();
        this.unresolvedTimings.Clear();

        foreach (var reading in this.drawProbe.Read())
        {
            this.frameTimings[reading.InternalName] = (reading.LastMs, 0);
        }

        foreach (var reading in this.updateProbe.Read())
        {
            if (this.roster.Resolver.Resolve(reading.HandlerKey) is not { } name)
            {
                this.unresolvedTimings.Add((reading.HandlerKey, reading.Ms));

                // A key the handler map has an answer for but couldn't settle (added under two
                // different plugins) is ambiguous, not unknown: it is reported separately, from
                // HandlerMap.AmbiguousKeys, so it should not also spend the unattributed cap.
                // While the background index is still filling in, everything looks unattributed;
                // recording those would spend the cap on keys that are only temporarily unknown.
                if (!this.roster.Indexing
                    && !this.roster.HandlerMap.Contains(reading.HandlerKey)
                    && this.unattributedHandlers.Count < MaxUnattributedHandlers)
                {
                    this.unattributedHandlers.Add(reading.HandlerKey);
                }

                continue;
            }

            var current = this.frameTimings.GetValueOrDefault(name);
            this.frameTimings[name] = (current.Draw, current.Update + reading.Ms);
        }

        this.pluginTimings.Clear();
        foreach (var (name, timing) in this.frameTimings)
        {
            this.pluginTimings.Add(new PluginTiming(name, timing.Draw, timing.Update));
        }

        var focused = Dalamud.Utility.Util.ApplicationIsActivated();
        var incidents = this.Engine.Process(new FrameSample(now, frame.FrameMs.Value, this.pluginTimings, frame.GcPauseMs, focused));
        if (this.CollectFrameTimes)
        {
            this.FrameTimes.Add(frame.FrameMs.Value);
        }

        this.TraceFrame(frame.FrameMs.Value, frame.GcPauseMs, frame.MainThreadBytes, focused, incidents.Count);
        foreach (var incident in incidents)
        {
            this.Handle(incident, now);
        }
    }

    private void TraceFrame(double frameMs, double gcPauseMs, long mainThreadBytes, bool focused, int incidentCount)
    {
        var average = this.frameBaseline.AverageMs;
        var worthTracing = incidentCount > 0 || this.frameBaseline.IsWorthTracing(frameMs, this.TraceSlowFrames);
        this.frameBaseline.Add(frameMs);
        if (!Diagnostics.Enabled || !worthTracing)
        {
            return;
        }

        var c = CultureInfo.InvariantCulture;
        var top = this.frameTimings
            .OrderByDescending(kv => kv.Value.Draw + kv.Value.Update)
            .Take(TracedPlugins)
            .Select(kv => string.Format(c, "{0} d{1:0.0} u{2:0.0}", kv.Key, kv.Value.Draw, kv.Value.Update));
        var unresolved = this.unresolvedTimings
            .OrderByDescending(u => u.Ms)
            .Take(TracedUnresolvedHandlers)
            .Select(u => string.Format(c, "{0} {1:0.0}", u.Key, u.Ms));

        // self is Culprit's previous tick, which ran inside the frame interval being reported.
        Diagnostics.Event(string.Format(
            c,
            "FRAME {0:0.0}ms avg={1:0.0} gc={2:0.0} mainAlloc={3:0.00}MB self={4:0.0} focused={5} suppressed={6} paused={7} incidents={8} plugins={9:0.0} [{10}] unresolved={11:0.0} [{12}]",
            frameMs,
            average,
            gcPauseMs,
            Megabytes.From(mainThreadBytes),
            this.lastTickMs,
            focused,
            this.Engine.Suppressed,
            this.Engine.Paused,
            incidentCount,
            this.frameTimings.Values.Sum(v => v.Draw + v.Update),
            string.Join(" | ", top),
            this.unresolvedTimings.Sum(u => u.Ms),
            string.Join(" | ", unresolved)));
    }

    private void OnSystemConfigChanged(object? sender, ConfigChangeEvent e)
    {
        if (e.Option is SystemConfigOption.Fps or SystemConfigOption.FPSInActive or SystemConfigOption.FPSDownAFK)
        {
            this.limiterDirty = true;
        }
    }

    // Raw values only until a trace shows what each number means in game.
    private void TraceLimiter()
    {
        var system = Services.GameConfig;
        var fps = system.TryGet(SystemConfigOption.Fps, out uint f) ? f.ToString(CultureInfo.InvariantCulture) : "?";
        var inactive = system.TryGet(SystemConfigOption.FPSInActive, out uint i) ? i.ToString(CultureInfo.InvariantCulture) : "?";
        var afk = system.TryGet(SystemConfigOption.FPSDownAFK, out uint a) ? a.ToString(CultureInfo.InvariantCulture) : "?";
        Diagnostics.Event($"LIMITER Fps={fps} FPSInActive={inactive} FPSDownAFK={afk} focused={Dalamud.Utility.Util.ApplicationIsActivated()}");
    }

    private void DrainErrors()
    {
        while (this.logProbe.TryDequeueError(out var raw))
        {
            var name = raw.PluginName ?? raw.Frames.Select(this.roster.InternalNameForAssembly).FirstOrDefault(n => n is not null);
            if (name is null || this.Engine.IsIgnored(name) || this.Engine.Paused)
            {
                continue;
            }

            this.Store.RecordError(name);
            if (this.Engine.Process(new ErrorEvent(raw.Timestamp, name, raw.Message)) is { } incident)
            {
                this.Handle(incident, raw.Timestamp);
            }
        }
    }

    /// <summary>Dalamud's own hitch warnings only matter when Culprit's own timing for that source is unavailable.</summary>
    private void DrainHitches()
    {
        while (this.logProbe.TryDequeueHitch(out var raw))
        {
            var parsed = HitchNameParser.Parse(raw.Name);
            if (Diagnostics.Enabled)
            {
                var owner = parsed.Kind switch
                {
                    HitchKind.Draw => this.roster.InternalNameForDisplay(parsed.Target),
                    HitchKind.Update => this.roster.Resolver.Resolve(parsed.Target) ?? this.roster.TypeIndex.OwnerOfHandlerKey(parsed.Target),
                    _ => null,
                };
                Diagnostics.Event(FormattableString.Invariant($"HITCH {raw.Name} {raw.Ms:0.0}>{raw.LimitMs:0} kind={parsed.Kind} owner={owner ?? "?"} suppressed={this.Engine.Suppressed}"));
            }

            HitchEvent? hitch = parsed.Kind switch
            {
                HitchKind.Draw when !this.drawProbe.Status.Available =>
                    new HitchEvent(raw.Timestamp, this.roster.InternalNameForDisplay(parsed.Target), raw.Ms, raw.LimitMs, "Draw"),
                HitchKind.Update when !this.updateProbe.Status.Available =>
                    new HitchEvent(raw.Timestamp, this.roster.Resolver.Resolve(parsed.Target), raw.Ms, raw.LimitMs, "Update"),
                _ => null,
            };

            if (hitch is not null && this.Engine.Process(hitch) is { } incident)
            {
                this.Handle(incident, raw.Timestamp);
            }
        }
    }

    private void Handle(Incident incident, DateTime now)
    {
        this.Store.Add(incident);
        var decision = this.Policy.Decide(incident, now);
        incident.Notified = decision.Notify;

        if (decision.Notify)
        {
            var title = ToastFormatter.Title(incident, incident.InternalName is { } n ? this.roster.DisplayName(n) : null);
            var body = ToastFormatter.Body(incident, this.Engine.Thresholds, decision.SuppressedSinceLast);
            this.notifier.Show(incident, title, body);
        }

        if (Diagnostics.Enabled)
        {
            Diagnostics.Event(FormattableString.Invariant($"INCIDENT {incident.Rule} {incident.InternalName ?? "(none)"} {incident.Value:0.0}>{incident.Limit:0.0} detail=[{incident.Detail}] toast={decision.Notify} heldSinceLastToast={decision.SuppressedSinceLast}"));
        }
    }
}
