using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace Culprit.Windows;

internal sealed class MainWindow : Window
{
    private static readonly Vector2 DefaultSize = new(780, 560);
    private static readonly Vector2 MinimumSize = new(520, 320);

    private const string Title = "CULPRIT";
    private const long StatusRefreshMs = 1000;

    private readonly Configuration config;
    private readonly Sampler sampler;
    private readonly Roster roster;
    private readonly LiveView liveView;
    private readonly IncidentsView incidentsView;
    private readonly SettingsPanel settingsPanel;
    private readonly List<(string Text, Vector4 Color, string? Hint)> pills = [];
    private long nextStatusRefresh;
    private bool showSettings;
    private bool showIncidents;

    public MainWindow(Configuration config, Sampler sampler, Roster roster, ReportBuilder reports, DevLoop devLoop)
        : base("Culprit###CulpritMain", Theme.CardFlags & ~ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.Size = DefaultSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints { MinimumSize = MinimumSize, MaximumSize = new Vector2(float.MaxValue) };
        this.config = config;
        this.sampler = sampler;
        this.roster = roster;
        this.liveView = new LiveView(config, sampler, reports);
        this.incidentsView = new IncidentsView(sampler, roster);
        this.settingsPanel = new SettingsPanel(config, sampler, roster, devLoop);
    }

    public override void PreDraw() => Theme.PushWindow();

    public override void PostDraw() => Theme.PopWindow();

    public override void Draw()
    {
        var open = this.IsOpen;
        if (Theme.Header(Title, ref open, "Hide. /culprit brings it back.", this.config.ShowHeaderLinks))
        {
            this.showSettings = !this.showSettings;
        }

        this.IsOpen = open;

        using var body = ImRaii.Child("##body", Vector2.Zero);
        if (!body)
        {
            return;
        }

        if (this.showSettings)
        {
            this.settingsPanel.Draw();
            ImGui.Spacing();
        }

        if (!this.config.DiscordNoticeDismissed)
        {
            DiscordNotice.Draw(
                this.config,
                "We now have a Discord!",
                "Help, ideas and release news for all of Vali's plugins.",
                "Join",
                ImGui.GetContentRegionAvail().X,
                markNew: false);
        }

        this.DrawStatus();
        ImGui.Spacing();
        this.DrawViewSwitch();

        if (this.showIncidents)
        {
            this.incidentsView.Draw();
        }
        else
        {
            this.liveView.Draw();
        }
    }

    private void DrawStatus()
    {
        var now = Environment.TickCount64;
        if (now >= this.nextStatusRefresh)
        {
            this.nextStatusRefresh = now + StatusRefreshMs;
            this.RefreshStatus();
        }

        for (var i = 0; i < this.pills.Count; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine();
            }

            var (text, color, hint) = this.pills[i];
            Theme.Pill(text, color, hint);
        }
    }

    private void RefreshStatus()
    {
        this.pills.Clear();
        this.pills.Add(this.sampler.Paused ? ("paused", Theme.Amber, "Detection is paused. Resume on the Live view.") : ("running", Theme.Green, null));

        foreach (var status in this.sampler.ProbeStatuses)
        {
            if (!status.Available)
            {
                this.pills.Add(($"{status.Name} unavailable", Theme.Red, status.Reason));
            }
        }

        foreach (var warning in this.sampler.TrackingWarnings)
        {
            this.pills.Add(("tracking off", Theme.Amber, warning));
        }

        if (this.sampler.ReducedMode)
        {
            this.pills.Add(("reduced mode", Theme.Amber, "Some signals are missing. Dalamud's internals may have changed; hover the red pills for the reason."));
        }

        if (this.roster.Indexing)
        {
            this.pills.Add(("indexing", Theme.Blue, "Indexing plugin assemblies for attribution."));
        }

        var c = CultureInfo.InvariantCulture;
        var pauseSeconds = this.sampler.GcTotalPauseMs / 1000;
        this.pills.Add((
            string.Format(c, "memory cleanup {0:0.0} s", pauseSeconds),
            Theme.Muted,
            string.Format(
                c,
                "Plugins share one pool of memory, and .NET cleans it up now and then.\n"
                + "While it does, plugins wait, and a long cleanup shows up as a stutter.\n"
                + "Since the game started this has taken {0:0.0} s ({1} full cleanups).\n"
                + "Culprit cannot tell which plugin made the mess, only that the cleanup happened.",
                pauseSeconds,
                this.sampler.GcGen2Collections)));
    }

    private void DrawViewSwitch()
    {
        using var colors = Theme.ControlColors();
        using var style = Theme.ControlStyle();
        if (ViewButton("Live", !this.showIncidents))
        {
            this.showIncidents = false;
        }

        ImGui.SameLine();
        if (ViewButton("Incidents", this.showIncidents))
        {
            this.showIncidents = true;
        }
    }

    private static bool ViewButton(string label, bool active)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Button, active ? Theme.Pressed : Theme.Track);
        return ImGui.Button(label);
    }
}
