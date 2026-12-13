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
        $"Only needed when reporting a problem with Culprit itself.\nWrites a detailed log to\n{Diagnostics.TracePath}";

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

        Tooltip("Warn when one plugin takes longer than this in a single frame.\nAt 60 FPS a whole frame is about 16 ms, so 40 ms is a hitch you can see.");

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

        Tooltip("Warn when a plugin costs this much every frame on average.\nSmall costs add up: 3 ms every frame is a fifth of a frame at 60 FPS.");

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

        Tooltip("How many seconds the sustained average covers.");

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

        Tooltip("Warn when a plugin writes this many errors to the Dalamud log within the error window.");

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

        Tooltip("How many seconds the error count covers.");

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        var unattributedMs = this.config.UnattributedMs;
        if (SliderDouble("Slow frame, no plugin (ms)", ref unattributedMs, 20, 1000, "%.0f"))
        {
            this.config.UnattributedMs = unattributedMs;
            applied = true;
        }

        Tooltip("Record any frame this long, even when no single plugin was over the stall limit.\nThese are usually loading screens, the game itself, or a memory cleanup.");

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextColored(Theme.Muted, "ALERTS");

        var cooldown = this.config.CooldownMinutes;
        if (SliderDouble("Pop-up cooldown (min)", ref cooldown, 0.1, 60, "%.1f"))
        {
            this.config.CooldownMinutes = cooldown;
            applied = true;
        }

        Tooltip("After a pop-up about a plugin, wait this long before another pop-up about the same plugin and problem.");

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

        Tooltip("Off: a plugin must slow the game again, at least 10 seconds after the first time and within\nthe repeat window, before you get a pop-up, so one-off costs like opening a window stay quiet. Every incident is still listed on the Incidents view.");

        if (!warnOnFirstIncident)
        {
            var repeatWindow = this.config.RepeatWindowMinutes;
            if (SliderDouble("Repeat window (min)", ref repeatWindow, 1, 120, "%.0f"))
            {
                this.config.RepeatWindowMinutes = repeatWindow;
                applied = true;
            }

            Tooltip("How close together the two incidents must be to get a pop-up.");

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                changed = true;
            }
        }

        var notifyUnattributed = this.config.NotifyUnattributed;
        if (ImGui.Checkbox("Pop-ups for slow frames with no plugin", ref notifyUnattributed))
        {
            this.config.NotifyUnattributed = notifyUnattributed;
            changed = true;
        }

        Tooltip("Slow frames where no single plugin was over the stall limit. The game itself causes most of these,\nso they are listed on the Incidents view but get no pop-up by default.");

        var muted = this.config.Muted;
        if (ImGui.Checkbox("Mute all toasts", ref muted))
        {
            this.config.Muted = muted;
            changed = true;
        }

        Tooltip("No pop-ups at all. Culprit keeps watching and the Incidents view keeps filling.");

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
