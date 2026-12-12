using System.Globalization;
using System.Numerics;
using System.Text;
using Culprit.Core.Models;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace Culprit.Windows;

internal sealed class IncidentsView
{
    private const string NoPlugin = "no plugin";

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
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            ImGui.InputTextWithHint("##filter", "Filter by plugin", ref this.filter, 64);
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
            7,
            ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV,
            ImGui.GetContentRegionAvail());
        if (!table)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, 62 * scale);
        ImGui.TableSetupColumn("Plugin", ImGuiTableColumnFlags.WidthFixed, 150 * scale);
        ImGui.TableSetupColumn("Rule", ImGuiTableColumnFlags.WidthFixed, 100 * scale);
        ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthFixed, 52 * scale);
        ImGui.TableSetupColumn("Limit", ImGuiTableColumnFlags.WidthFixed, 42 * scale);
        ImGui.TableSetupColumn("Toast", ImGuiTableColumnFlags.WidthFixed, 40 * scale);
        ImGui.TableSetupColumn("Detail", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();

        foreach (var row in this.rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Muted, row.Time);
            ImGui.TableNextColumn();
            ImGui.TextColored(row.Incident.InternalName is null ? Theme.Muted : Theme.Bright, row.Name);
            ImGui.TableNextColumn();
            Theme.Pill(row.Rule, RuleColor(row.Incident.Rule));
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Bright, row.Value);
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Muted, row.Limit);
            ImGui.TableNextColumn();
            ImGui.TextColored(row.Incident.Notified ? Theme.Bright : Theme.Muted, row.Incident.Notified ? "yes" : "no");
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(row.Incident.Notified ? "Shown as a toast" : "Logged only (cooldown, mute, or unattributed)");
            }

            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Bright, row.Incident.Detail);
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
                this.rows.Add(new Row(incident, name));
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
        IncidentRule.UnattributedStall => "Unattributed",
        _ => rule.ToString(),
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
              .Append('\t').Append(i.Detail)
              .Append('\t').Append(i.Notified ? "toast" : "log")
              .AppendLine();
        }

        return sb.ToString();
    }

    private sealed class Row(Incident incident, string name)
    {
        public Incident Incident { get; } = incident;

        public string Name { get; } = name;

        public string Time { get; } = incident.Timestamp.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        public string Rule { get; } = RuleName(incident.Rule);

        public string Value { get; } = incident.Value.ToString("0.0", CultureInfo.InvariantCulture);

        public string Limit { get; } = incident.Limit.ToString("0", CultureInfo.InvariantCulture);
    }
}
