using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace Culprit.Windows;

internal sealed class SettingsPanel
{
    private readonly Configuration config;
    private readonly Sampler sampler;
    private const float ItemWidth = 260;

    private static readonly string TraceHint =
        $"Writes long frames, incidents, toast decisions and Dalamud hitch warnings to\n{Diagnostics.TracePath}\nfor debugging Culprit itself.";

    private readonly Roster roster;
    private readonly DevLoop devLoop;

    public SettingsPanel(Configuration config, Sampler sampler, Roster roster, DevLoop devLoop)
    {
        this.config = config;
        this.sampler = sampler;
        this.roster = roster;
        this.devLoop = devLoop;
    }

    public void Draw()
    {
        using var colors = Theme.ControlColors();
        using var style = Theme.ControlStyle();
        using var width = ImRaii.ItemWidth(ItemWidth * ImGuiHelpers.GlobalScale);

        var changed = false;
        var applied = false;

        ImGui.TextColored(Theme.Muted, "DETECTION");

        var stallMs = this.config.StallMs;
        if (SliderDouble("Stall (ms in one frame)", ref stallMs, 5, 500, "%.0f"))
        {
            this.config.StallMs = stallMs;
            applied = true;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        var sustainedMs = this.config.SustainedMs;
        if (SliderDouble("Sustained (ms per frame average)", ref sustainedMs, 0.5, 50, "%.1f"))
        {
            this.config.SustainedMs = sustainedMs;
            applied = true;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        var sustainedWindow = this.config.SustainedWindowSeconds;
        if (SliderDouble("Sustained window (s)", ref sustainedWindow, 1, 60, "%.0f"))
        {
            this.config.SustainedWindowSeconds = sustainedWindow;
            applied = true;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        var errorCount = this.config.ErrorCount;
        if (SliderInt("Errors before warning", ref errorCount, 1, 100))
        {
            this.config.ErrorCount = errorCount;
            applied = true;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        var errorWindow = this.config.ErrorWindowSeconds;
        if (SliderDouble("Error window (s)", ref errorWindow, 5, 600, "%.0f"))
        {
            this.config.ErrorWindowSeconds = errorWindow;
            applied = true;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        var unattributedMs = this.config.UnattributedMs;
        if (SliderDouble("Unattributed frame (ms)", ref unattributedMs, 20, 1000, "%.0f"))
        {
            this.config.UnattributedMs = unattributedMs;
            applied = true;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextColored(Theme.Muted, "ALERTS");

        var cooldown = this.config.CooldownMinutes;
        if (SliderDouble("Cooldown per plugin and rule (min)", ref cooldown, 0.1, 60, "%.1f"))
        {
            this.config.CooldownMinutes = cooldown;
            applied = true;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        var warnOnFirstIncident = this.config.WarnOnFirstIncident;
        if (ImGui.Checkbox("Warn on the first incident", ref warnOnFirstIncident))
        {
            this.config.WarnOnFirstIncident = warnOnFirstIncident;
            changed = true;
        }

        Tooltip("Off: a plugin must stall or drain twice within the repeat window before you get a toast, so one-off costs like opening a window stay quiet. Every incident is still recorded on the Incidents tab.");

        if (!warnOnFirstIncident)
        {
            var repeatWindow = this.config.RepeatWindowMinutes;
            if (SliderDouble("Repeat window (min)", ref repeatWindow, 1, 120, "%.0f"))
            {
                this.config.RepeatWindowMinutes = repeatWindow;
                applied = true;
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                changed = true;
            }
        }

        var notifyUnattributed = this.config.NotifyUnattributed;
        if (ImGui.Checkbox("Toast unattributed stalls", ref notifyUnattributed))
        {
            this.config.NotifyUnattributed = notifyUnattributed;
            changed = true;
        }

        Tooltip("Frames over the unattributed limit where no plugin crossed the stall limit. The game itself causes most of these, so they are logged but not shown by default.");

        var muted = this.config.Muted;
        if (ImGui.Checkbox("Mute all toasts", ref muted))
        {
            this.config.Muted = muted;
            changed = true;
        }

        Tooltip("Detection and the incident log keep running.");

        var debug = this.config.DebugTrace;
        if (ImGui.Checkbox("Debug trace", ref debug))
        {
            this.config.DebugTrace = debug;
            changed = true;
        }

        Tooltip(TraceHint);

        var developerModeChanged = false;
        if (Services.PluginInterface.IsDev)
        {
            var developer = this.config.DeveloperMode;
            if (ImGui.Checkbox("Developer mode", ref developer))
            {
                this.config.DeveloperMode = developer;
                developerModeChanged = true;
                changed = true;
            }

            Tooltip("Writes snapshot.json and reads commands.txt in the config folder so an external tool can read state and send commands.");
        }

        ImGui.Spacing();
        ImGui.TextColored(Theme.Muted, "IGNORED PLUGINS");
        if (this.config.IgnoredPlugins.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "None. Tick Ignore on the Live view to add one.");
        }

        string? remove = null;
        foreach (var name in this.config.IgnoredPlugins)
        {
            using var id = ImRaii.PushId(name);
            if (ImGuiComponents.IconButton("##remove", FontAwesomeIcon.Times))
            {
                remove = name;
            }

            ImGui.SameLine();
            ImGui.TextUnformatted(this.roster.DisplayName(name) ?? name);
        }

        if (remove is not null)
        {
            this.config.IgnoredPlugins.Remove(remove);
            changed = true;
        }

        if (changed)
        {
            this.config.Save();
            this.sampler.ApplyConfig();
        }

        if (developerModeChanged)
        {
            this.devLoop.SetEnabled(this.config.DeveloperMode);
        }
        else if (applied)
        {
            this.sampler.ApplyConfig();
        }
    }

    private static bool SliderDouble(string label, ref double value, double min, double max, string format)
    {
        var f = (float)value;
        if (ImGui.SliderFloat(label, ref f, (float)min, (float)max, format))
        {
            value = f;
            return true;
        }

        return false;
    }

    private static bool SliderInt(string label, ref int value, int min, int max)
    {
        var v = value;
        if (ImGui.SliderInt(label, ref v, min, max))
        {
            value = v;
            return true;
        }

        return false;
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(text);
        }
    }
}
