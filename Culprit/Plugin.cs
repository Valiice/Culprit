using Culprit.Core;
using Culprit.Probes;
using Culprit.Windows;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace Culprit;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/culprit";

    private readonly Configuration config;
    private readonly WindowSystem windowSystem = new("Culprit");
    private readonly Roster? roster;
    private readonly DrawStatsProbe? drawProbe;
    private readonly UpdateStatsProbe? updateProbe;
    private readonly LogProbe? logProbe;
    private readonly Sampler? sampler;
    private readonly IncidentHistoryFile? history;
    private readonly ReportBuilder? reports;
    private readonly DevLoop? devLoop;
    private readonly MainWindow? mainWindow;
    private readonly ChangelogWindow? changelogWindow;
    private readonly DevBridge? devBridge;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Services>();
        this.config = Configuration.Load(pluginInterface);
        this.config.DeveloperMode &= pluginInterface.IsDev;
        Diagnostics.Start(this.config.DebugTrace || this.config.DeveloperMode);

        // Dalamud never calls Dispose on a plugin whose ctor threw, so tear down ourselves.
        try
        {
            var internals = new DalamudInternals();
            this.roster = new Roster(pluginInterface, internals);
            this.drawProbe = new DrawStatsProbe(internals);
            this.updateProbe = new UpdateStatsProbe(internals);
            this.logProbe = new LogProbe(internals);

            var notifier = new Notifier();
            this.sampler = new Sampler(this.config, this.roster, this.drawProbe, this.updateProbe, this.logProbe, notifier);
            this.history = new IncidentHistoryFile(this.sampler.Store);

            this.reports = new ReportBuilder(this.config, this.sampler, this.roster);
            this.devLoop = new DevLoop(this.config, this.sampler, this.reports, this.roster);
            this.devLoop.SetEnabled(this.config.DeveloperMode);

            var current = typeof(Plugin).Assembly.GetName().Version ?? new Version();
            var all = LoadChangelog();
            // Dev builds keep the csproj version, so notes for the next release would otherwise be hidden.
            var releases = pluginInterface.IsDev ? all : Changelog.Shipped(all, current);
            var seenUpTo = releases.Select(r => r.Version).Append(current).Max()!;
            var changelog = new ChangelogWindow(releases, this.config, () => MarkSeen(this.config, seenUpTo));
            this.changelogWindow = changelog;
            this.mainWindow = new MainWindow(this.config, this.sampler, this.roster, this.reports, this.devLoop);
            this.windowSystem.AddWindow(this.mainWindow);
            this.windowSystem.AddWindow(changelog);

            var unseen = Changelog.Unseen(releases, this.config.LastSeenVersion, freshInstall: pluginInterface.Reason == PluginLoadReason.Installer);
            Diagnostics.Event($"changelog: last seen {this.config.LastSeenVersion ?? "none"}, running {current}, {releases.Count} releases, {unseen.Count} unseen, load reason {pluginInterface.Reason}");
            if (unseen.Count > 0)
            {
                changelog.Show(unseen);
            }
            else
            {
                MarkSeen(this.config, seenUpTo);
            }

            pluginInterface.UiBuilder.Draw += this.windowSystem.Draw;
            pluginInterface.UiBuilder.OpenConfigUi += this.OpenMain;
            pluginInterface.UiBuilder.OpenMainUi += this.OpenMain;

            Services.CommandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
            {
                HelpMessage = "Open Culprit. \"/culprit pause\" and \"/culprit resume\" toggle detection, \"/culprit reset\" clears counters, \"/culprit report\" saves a text report you can share.",
            });

            this.devBridge = new DevBridge(
                "Culprit",
                this.DevState,
                new Dictionary<string, Action>
                {
                    ["open"] = this.OpenMain,
                    ["close"] = () => this.mainWindow.IsOpen = false,
                    ["trace-on"] = () => Diagnostics.Enabled = true,
                    ["trace-off"] = () => Diagnostics.Enabled = false,
                    ["reset"] = this.sampler.Reset,
                    ["report"] = this.SaveReport,
                    ["changelog"] = () => changelog.Show([]),
                    ["close-changelog"] = () => changelog.IsOpen = false,
                    ["discord-reset"] = () => this.config.DiscordNoticeDismissed = false,
                });

            foreach (var status in this.sampler.ProbeStatuses)
            {
                if (status.Available)
                {
                    Services.Log.Info($"[Probe] {status.Name}: available");
                }
                else
                {
                    Services.Log.Warning($"[Probe] {status.Name}: unavailable, {status.Reason}");
                }
            }

            if (this.sampler.ReducedMode)
            {
                notifier.ShowReducedMode(this.sampler.ProbeStatuses.Where(s => !s.Available).Select(s => s.Name));
            }
        }
        catch
        {
            this.Teardown();
            throw;
        }
    }

    public void Dispose() => this.Teardown();

    private void Teardown()
    {
        Guard(() => this.devBridge?.Dispose(), "dev bridge");
        Guard(() => Services.CommandManager.RemoveHandler(CommandName), "command handler");
        Guard(
            () =>
            {
                Services.PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
                Services.PluginInterface.UiBuilder.OpenConfigUi -= this.OpenMain;
                Services.PluginInterface.UiBuilder.OpenMainUi -= this.OpenMain;
                this.windowSystem.RemoveAllWindows();
            },
            "UI wiring");

        // Reverse construction order: the sampler stops ticking before the probes it reads are
        // disposed, and the probes restore Dalamud's stats switches last of all.
        Guard(() => this.devLoop?.Dispose(), "developer loop");
        Guard(() => this.history?.Dispose(), "incident history");
        Guard(() => this.sampler?.Dispose(), "sampler");
        Guard(() => this.logProbe?.Dispose(), "log probe");
        Guard(() => this.updateProbe?.Dispose(), "update stats probe");
        Guard(() => this.drawProbe?.Dispose(), "draw stats probe");
        Guard(() => this.roster?.Dispose(), "roster");
        Guard(Diagnostics.Stop, "trace");
    }

    private static void Guard(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Services.Log.Error(e, $"Culprit teardown: {what} failed");
        }
    }

    private void OnCommand(string command, string args)
    {
        if (this.sampler is null)
        {
            return;
        }

        switch (args.Trim().ToLowerInvariant())
        {
            case "pause":
                this.sampler.Paused = true;
                Services.Log.Info("Culprit paused");
                break;
            case "resume":
                this.sampler.Paused = false;
                Services.Log.Info("Culprit resumed");
                break;
            case "reset":
                this.sampler.Reset();
                Services.Log.Info("Culprit counters reset");
                break;
            case "report":
                this.SaveReport();
                break;
            default:
                this.OpenMain();
                break;
        }
    }

    private void SaveReport()
    {
        if (this.reports is null)
        {
            return;
        }

        try
        {
            var path = this.reports.Save();
            Services.ChatGui.Print($"[Culprit] Report saved to {path}");
        }
        catch (Exception e)
        {
            Services.Log.Error(e, "Culprit could not save the report");
            Services.ChatGui.PrintError($"[Culprit] Could not save the report: {e.Message}");
        }
    }

    private object DevState() => new
    {
        windowOpen = this.mainWindow?.IsOpen ?? false,
        changelogOpen = this.changelogWindow?.IsOpen ?? false,
        lastSeen = this.config.LastSeenVersion,
        discordDismissed = this.config.DiscordNoticeDismissed,
        showHeaderLinks = this.config.ShowHeaderLinks,
        trace = Diagnostics.Enabled,
        paused = this.sampler!.Paused,
        reducedMode = this.sampler.ReducedMode,
        devLoop = this.devLoop?.Enabled ?? false,
        probes = this.sampler.ProbeStatuses,
        warnings = this.sampler.TrackingWarnings,
        incidents = this.sampler.Store.Count,
        recent = this.sampler.Store.NewestFirst().Take(20),
    };

    private static IReadOnlyList<Release> LoadChangelog()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("CHANGELOG.md");
        if (stream is null)
        {
            return [];
        }

        using var reader = new StreamReader(stream);
        return Changelog.Parse(reader.ReadToEnd());
    }

    private static void MarkSeen(Configuration config, Version seen)
    {
        var version = seen.ToString();
        if (config.LastSeenVersion == version)
        {
            return;
        }

        config.LastSeenVersion = version;
        config.Save();
        Diagnostics.Event($"changelog seen up to {version}");
    }

    private void OpenMain()
    {
        if (this.mainWindow is { } window)
        {
            window.IsOpen = true;
        }
    }
}
