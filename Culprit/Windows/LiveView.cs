using System.Globalization;
using Culprit.Core.Reporting;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace Culprit.Windows;

internal sealed class LiveView
{
    private const long RowRefreshMs = 250;
    private const double QuietAverageMs = 1.0;
    private const ImGuiTableColumnFlags NumberColumn = ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending;

    private static readonly Column[] Columns =
    [
        new("Plugin", 0, ImGuiTableColumnFlags.WidthStretch, (a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase)),
        new("Draw last", 62, NumberColumn, By(r => r.LastDrawMs)),
        new("Draw max", 62, NumberColumn, By(r => r.LongestDrawMs)),
        new("Update last", 72, NumberColumn, By(r => r.LastUpdateMs)),
        new("Update max", 72, NumberColumn, By(r => r.LongestUpdateMs)),
        new("5 s avg", 52, NumberColumn, By(r => r.AverageMs)),
        new("Errors", 46, NumberColumn, By(r => r.Errors)),
        new("Incidents", 60, NumberColumn | ImGuiTableColumnFlags.DefaultSort, By(r => r.Incidents)),
        new("Ignore", 46, ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort, null),
    ];
    private static readonly TimeSpan SaveMessageTime = TimeSpan.FromSeconds(5);

    private readonly Configuration config;
    private readonly Sampler sampler;
    private readonly ReportBuilder reports;
    private readonly List<Row> rows = [];
    private long nextRowRefresh;
    private Comparison<ReportPluginRow>? sortBy;
    private bool sortAscending;
    private DateTime? savedAt;
    private string? savedMessage;
    private bool saveFailed;

    public LiveView(Configuration config, Sampler sampler, ReportBuilder reports)
    {
        this.config = config;
        this.sampler = sampler;
        this.reports = reports;
    }

    public void Draw()
    {
        this.DrawToolbar();
        this.DrawTable();
    }

    private void DrawToolbar()
    {
        using var colors = Theme.ControlColors();
        using var style = Theme.ControlStyle();

        if (ImGui.Button(this.sampler.Paused ? "Resume" : "Pause"))
        {
            this.sampler.Paused = !this.sampler.Paused;
        }

        ImGui.SameLine();
        if (ImGui.Button("Reset counters"))
        {
            this.sampler.Reset();
            this.nextRowRefresh = 0;
        }

        ImGui.SameLine();
        if (ImGui.Button("Copy report"))
        {
            this.RunReport(() =>
            {
                ImGui.SetClipboardText(this.reports.Build());
                return "Report copied to the clipboard";
            });
        }

        ImGui.SameLine();
        if (ImGui.Button("Save report"))
        {
            this.RunReport(() => $"Saved to {this.reports.Save()}");
        }

        ImGui.SameLine();
        var showAll = this.config.ShowAllPlugins;
        if (ImGui.Checkbox("Show all plugins", ref showAll))
        {
            this.config.ShowAllPlugins = showAll;
            this.config.Save();
            this.nextRowRefresh = 0;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Off: only plugins with an incident, an error, or a 5 s average of 1 ms or more are listed.");
        }

        if (this.savedAt is { } at && DateTime.UtcNow - at < SaveMessageTime && this.savedMessage is { } message)
        {
            ImGui.TextColored(this.saveFailed ? Theme.Red : Theme.Muted, message);
        }
    }

    private void RunReport(Func<string> action)
    {
        try
        {
            this.savedMessage = action();
            this.saveFailed = false;
        }
        catch (Exception e)
        {
            Services.Log.Error(e, "Culprit could not build the report");
            this.savedMessage = $"Could not save the report: {e.Message}";
            this.saveFailed = true;
        }

        this.savedAt = DateTime.UtcNow;
    }

    private void DrawTable()
    {
        var now = Environment.TickCount64;
        if (now >= this.nextRowRefresh)
        {
            this.nextRowRefresh = now + RowRefreshMs;
            this.RefreshRows();
        }

        if (this.rows.Count == 0)
        {
            ImGui.TextColored(Theme.Green, "No plugin has caused a hiccup yet.");
            return;
        }

        using var table = ImRaii.Table(
            "##live",
            Columns.Length,
            ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Sortable | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV,
            ImGui.GetContentRegionAvail());
        if (!table)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var column in Columns)
        {
            ImGui.TableSetupColumn(column.Name, column.Flags, column.Width * scale);
        }

        ImGui.TableHeadersRow();

        var sortSpecs = ImGui.TableGetSortSpecs();
        if (sortSpecs.SpecsDirty)
        {
            this.sortBy = Columns[sortSpecs.Specs.ColumnIndex].Compare;
            this.sortAscending = sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending;
            sortSpecs.SpecsDirty = false;
            this.SortRows();
        }

        var thresholds = this.sampler.Engine.Thresholds;
        foreach (var row in this.rows)
        {
            var data = row.Data;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(data.Ignored ? Theme.Muted : Theme.Bright, data.DisplayName);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(data.InternalName);
            }

            Theme.Bar((float)(data.AverageMs / thresholds.SustainedMs), data.AverageMs > thresholds.SustainedMs ? Theme.Red : Theme.Blue);

            Ms(row.DrawLast, data.LastDrawMs > thresholds.StallMs);
            Ms(row.DrawMax, data.LongestDrawMs > thresholds.StallMs);
            Ms(row.UpdateLast, data.LastUpdateMs > thresholds.StallMs);
            Ms(row.UpdateMax, data.LongestUpdateMs > thresholds.StallMs);
            Ms(row.Average, data.AverageMs > thresholds.SustainedMs);
            Count(row.Errors, data.Errors);
            Count(row.Incidents, data.Incidents);

            ImGui.TableNextColumn();
            var ignore = data.Ignored;
            if (ImGui.Checkbox(row.IgnoreId, ref ignore))
            {
                this.SetIgnored(data.InternalName, ignore);
            }
        }
    }

    private void RefreshRows()
    {
        this.rows.Clear();
        var showAll = this.config.ShowAllPlugins;
        foreach (var data in this.reports.Rows())
        {
            if (showAll || data.Incidents > 0 || data.Errors > 0 || data.AverageMs >= QuietAverageMs)
            {
                this.rows.Add(new Row(data));
            }
        }

        this.SortRows();
    }

    private void SortRows()
    {
        if (this.sortBy is not { } compare)
        {
            return;
        }

        var direction = this.sortAscending ? 1 : -1;
        this.rows.Sort((a, b) => compare(a.Data, b.Data) * direction);
    }

    private static Comparison<ReportPluginRow> By(Func<ReportPluginRow, double> value) => (a, b) => value(a).CompareTo(value(b));

    private void SetIgnored(string internalName, bool ignore)
    {
        if (ignore)
        {
            this.config.IgnoredPlugins.Add(internalName);
        }
        else
        {
            this.config.IgnoredPlugins.RemoveAll(n => string.Equals(n, internalName, StringComparison.OrdinalIgnoreCase));
        }

        this.config.Save();
        this.sampler.ApplyConfig();
        this.nextRowRefresh = 0;
    }

    private static void Ms(string text, bool over)
    {
        ImGui.TableNextColumn();
        ImGui.TextColored(over ? Theme.Red : Theme.Bright, text);
    }

    private static void Count(string text, int value)
    {
        ImGui.TableNextColumn();
        ImGui.TextColored(value == 0 ? Theme.Muted : Theme.Amber, text);
    }

    private sealed record Column(string Name, float Width, ImGuiTableColumnFlags Flags, Comparison<ReportPluginRow>? Compare);

    private sealed class Row(ReportPluginRow data)
    {
        public ReportPluginRow Data { get; } = data;

        public string DrawLast { get; } = Format(data.LastDrawMs);

        public string DrawMax { get; } = Format(data.LongestDrawMs);

        public string UpdateLast { get; } = Format(data.LastUpdateMs);

        public string UpdateMax { get; } = Format(data.LongestUpdateMs);

        public string Average { get; } = Format(data.AverageMs);

        public string Errors { get; } = data.Errors.ToString(CultureInfo.InvariantCulture);

        public string Incidents { get; } = data.Incidents.ToString(CultureInfo.InvariantCulture);

        public string IgnoreId { get; } = $"##ignore{data.InternalName}";

        private static string Format(double ms) => ms.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
