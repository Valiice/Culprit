using Dalamud.Bindings.ImGui;

namespace Culprit.Windows;

internal sealed record TableColumn<TRow>(
    string Name,
    float Weight,
    ImGuiTableColumnFlags Flags = ImGuiTableColumnFlags.WidthStretch,
    Comparison<TRow>? Compare = null,
    string? Hint = null)
{
    public static void SetupAll(IReadOnlyList<TableColumn<TRow>> columns)
    {
        foreach (var column in columns)
        {
            ImGui.TableSetupColumn(column.Name, column.Flags, column.Weight);
        }

        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        for (var i = 0; i < columns.Count; i++)
        {
            ImGui.TableSetColumnIndex(i);
            ImGui.TableHeader(columns[i].Name);
            if (columns[i].Hint is { } hint && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(hint);
            }
        }
    }
}
