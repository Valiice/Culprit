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
    private const int PluginColumn = 0;
    private const int IncidentsColumn = 7;
    private static readonly TimeSpan SaveMessageTime = TimeSpan.FromSeconds(5);

    private readonly Configuration config;
    private readonly Sampler sampler;
    private readonly ReportBuilder reports;
    private readonly List<Row> rows = [];
    private long nextRowRefresh;
    private int sortColumn = IncidentsColumn;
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
            9,
            ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Sortable | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV,
            MainWindow.ListSize);
        if (!table)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TableSetupScrollFreeze(0, 1);
        const ImGuiTableColumnFlags number = ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending;
        ImGui.TableSetupColumn("Plugin", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Draw last", number, 62 * scale);
        ImGui.TableSetupColumn("Draw max", number, 62 * scale);
        ImGui.TableSetupColumn("Update last", number, 72 * scale);
        ImGui.TableSetupColumn("Update max", number, 72 * scale);
        ImGui.TableSetupColumn("5 s avg", number, 52 * scale);
        ImGui.TableSetupColumn("Errors", number, 46 * scale);
        ImGui.TableSetupColumn("Incidents", number | ImGuiTableColumnFlags.DefaultSort, 60 * scale);
        ImGui.TableSetupColumn("Ignore", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort, 46 * scale);
        ImGui.TableHeadersRow();

        var sortSpecs = ImGui.TableGetSortSpecs();
        if (sortSpecs.SpecsDirty)
        {
            this.sortColumn = sortSpecs.Specs.ColumnIndex;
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
        var column = this.sortColumn;
        var direction = this.sortAscending ? 1 : -1;
        this.rows.Sort((a, b) =>
        {
            var order = column == PluginColumn
                ? string.Compare(a.Data.DisplayName, b.Data.DisplayName, StringComparison.OrdinalIgnoreCase)
                : SortValue(a.Data, column).CompareTo(SortValue(b.Data, column));
            return order * direction;
        });
    }

    private static double SortValue(ReportPluginRow data, int column) => column switch
    {
        1 => data.LastDrawMs,
        2 => data.LongestDrawMs,
        3 => data.LastUpdateMs,
        4 => data.LongestUpdateMs,
        5 => data.AverageMs,
        6 => data.Errors,
        _ => data.Incidents,
    };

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
