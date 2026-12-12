using Dalamud.Bindings.ImGui;

namespace Culprit.Windows;

internal sealed record TableColumn<TRow>(
    string Name,
    float Weight,
    ImGuiTableColumnFlags Flags = ImGuiTableColumnFlags.WidthStretch,
    Comparison<TRow>? Compare = null)
{
    public static void SetupAll(IReadOnlyList<TableColumn<TRow>> columns)
    {
        foreach (var column in columns)
        {
            ImGui.TableSetupColumn(column.Name, column.Flags, column.Weight);
        }

        ImGui.TableHeadersRow();
    }
}
