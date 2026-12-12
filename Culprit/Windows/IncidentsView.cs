using System.Globalization;
using System.Numerics;
using System.Text;
using Culprit.Core.Alerting;
using Culprit.Core.Models;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace Culprit.Windows;

internal sealed class IncidentsView
{
    private const string NoPlugin = "no plugin";
    private const float FilterWidth = 220;
    private const int FilterMaxLength = 64;
    private const float DetailTooltipWidth = 420;

    private static readonly TableColumn<Row>[] Columns =
    [
        new("Time", 0.8f),
        new("Plugin", 1.8f, Hint: "The plugin Culprit blames. \"no plugin\" means the frame was slow but no single plugin was over the limit."),
        new("Rule", 1.3f, Hint: "Why it was recorded. Hover a label for what it means."),
        new("Value", 0.7f, Hint: "What was measured: milliseconds, or a number of errors."),
        new("Limit", 0.6f, Hint: "The setting it went over."),
        new("Pop-up", 0.6f, Hint: "Whether Culprit showed you a pop-up for it."),
        new("Detail", 3.5f, Hint: "What happened, in plain words. Hover a row to read all of it."),
    ];

    private readonly Sampler sampler;
    private readonly Roster roster;
    private readonly List<Row> rows = [];
    private string filter = string.Empty;
    private string cachedFilter = string.Empty;
    private int cachedVersion = -1;
    private string countText = string.Empty;

    public IncidentsView(Sampler sampler, Roster roster)
    {
        this.sampler = sampler;
        this.roster = roster;
    }

    public void Draw()
    {
        this.RefreshIfChanged();

        using (Theme.ControlColors())
        using (Theme.ControlStyle())
        {
            ImGui.SetNextItemWidth(FilterWidth * ImGuiHelpers.GlobalScale);
            ImGui.InputTextWithHint("##filter", "Filter by plugin", ref this.filter, FilterMaxLength);
            ImGui.SameLine();
            if (ImGui.Button("Copy"))
            {
                ImGui.SetClipboardText(AsText(this.rows));
            }
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, this.countText);

        using var table = ImRaii.Table(
            "##incidents",
            Columns.Length,
            ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV,
            ImGui.GetContentRegionAvail());
        if (!table)
        {
            return;
        }

        ImGui.TableSetupScrollFreeze(0, 1);
        TableColumn<Row>.SetupAll(Columns);

        foreach (var row in this.rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Muted, row.Time);
            ImGui.TableNextColumn();
            ImGui.TextColored(row.Incident.InternalName is null ? Theme.Muted : Theme.Bright, row.Name);
            ImGui.TableNextColumn();
            Theme.Pill(row.Rule, RuleColor(row.Incident.Rule), RuleHint(row.Incident.Rule));
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Bright, row.Value);
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Muted, row.Limit);
            ImGui.TableNextColumn();
            ImGui.TextColored(row.Incident.Notified ? Theme.Bright : Theme.Muted, row.Incident.Notified ? "yes" : "no");
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(row.Incident.Notified ? "Shown as a pop-up" : "Recorded only: muted, too soon after the last pop-up, or no plugin to blame");
            }

            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Bright, row.Description);
            if (ImGui.IsItemHovered())
            {
                using var tooltip = ImRaii.Tooltip();
                ImGui.PushTextWrapPos(DetailTooltipWidth * ImGuiHelpers.GlobalScale);
                ImGui.TextUnformatted(row.Description);
                ImGui.PopTextWrapPos();
            }
        }
    }

    private void RefreshIfChanged()
    {
        var store = this.sampler.Store;
        if (store.Version == this.cachedVersion && this.filter == this.cachedFilter)
        {
            return;
        }

        this.cachedVersion = store.Version;
        this.cachedFilter = this.filter;
        this.rows.Clear();
        foreach (var incident in store.NewestFirst())
        {
            var name = incident.InternalName is { } n ? this.roster.DisplayName(n) ?? n : NoPlugin;
            if (this.filter.Length == 0 || name.Contains(this.filter, StringComparison.OrdinalIgnoreCase))
            {
                this.rows.Add(new Row(incident, name, ToastFormatter.Describe(incident, this.sampler.Engine.Thresholds)));
            }
        }

        this.countText = $"{this.rows.Count} of {store.Count}";
    }

    private static Vector4 RuleColor(IncidentRule rule) => rule switch
    {
        IncidentRule.Stall => Theme.Red,
        IncidentRule.Sustained or IncidentRule.Errors => Theme.Amber,
        _ => Theme.Muted,
    };

    private static string RuleName(IncidentRule rule) => rule switch
    {
        IncidentRule.Stall => "Stall",
        IncidentRule.Sustained => "Sustained",
        IncidentRule.Errors => "Errors",
        IncidentRule.UnattributedStall => "No plugin",
        _ => rule.ToString(),
    };

    private static string? RuleHint(IncidentRule rule) => rule switch
    {
        IncidentRule.Stall => "One frame where this plugin took longer than the stall limit: a freeze you can see.",
        IncidentRule.Sustained => "This plugin's average cost stayed above the sustained limit: a constant drag on your frame rate.",
        IncidentRule.Errors => "This plugin wrote many errors to the log in a short time.",
        IncidentRule.UnattributedStall => "A long frame where no single plugin was over the limit. Usually a loading screen, the game itself, or a memory cleanup.",
        _ => null,
    };

    private static string AsText(IEnumerable<Row> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            var i = row.Incident;
            sb.Append(i.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
              .Append('\t').Append(row.Name)
              .Append('\t').Append(row.Rule)
              .Append('\t').Append(row.Value)
              .Append('\t').Append(row.Limit)
              .Append('\t').Append(row.Description)
              .Append('\t').Append(i.Notified ? "pop-up" : "recorded")
              .AppendLine();
        }

        return sb.ToString();
    }

    private sealed class Row(Incident incident, string name, string description)
    {
        public string Description { get; } = description;

        public Incident Incident { get; } = incident;

        public string Name { get; } = name;

        public string Time { get; } = incident.Timestamp.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        public string Rule { get; } = RuleName(incident.Rule);

        public string Value { get; } = incident.Value.ToString("0.0", CultureInfo.InvariantCulture);

        public string Limit { get; } = incident.Limit.ToString("0", CultureInfo.InvariantCulture);
    }
}
