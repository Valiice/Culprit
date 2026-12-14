using Culprit.Core;
using Culprit.Core.Alerting;
using Dalamud.Configuration;
using Dalamud.Plugin;

namespace Culprit;

public class Configuration : IPluginConfiguration
{
    public const double DefaultStallMs = 40;

    public const double DefaultSustainedMs = 3;

    public const double DefaultSustainedWindowSeconds = 5;

    public const int DefaultErrorCount = 5;

    public const double DefaultErrorWindowSeconds = 60;

    public const double DefaultUnattributedMs = 100;

    public const double DefaultCooldownMinutes = 5;

    public const double DefaultRepeatWindowMinutes = 10;

    public int Version { get; set; } = 2;

    public double StallMs { get; set; } = DefaultStallMs;

    public double SustainedMs { get; set; } = DefaultSustainedMs;

    public double SustainedWindowSeconds { get; set; } = DefaultSustainedWindowSeconds;

    public int ErrorCount { get; set; } = DefaultErrorCount;

    public double ErrorWindowSeconds { get; set; } = DefaultErrorWindowSeconds;

    public double UnattributedMs { get; set; } = DefaultUnattributedMs;

    public double CooldownMinutes { get; set; } = DefaultCooldownMinutes;

    public bool NotifyUnattributed { get; set; } = false;

    public bool WarnOnFirstIncident { get; set; } = false;

    public double RepeatWindowMinutes { get; set; } = DefaultRepeatWindowMinutes;

    public bool Muted { get; set; } = false;

    public bool DebugTrace { get; set; } = false;

    public bool DeveloperMode { get; set; } = false;

    public bool ShowAllPlugins { get; set; } = false;

    public List<string> IgnoredPlugins { get; set; } = [];

    public string? LastSeenVersion { get; set; }

    public bool DiscordNoticeDismissed { get; set; }

    public bool ShowHeaderLinks { get; set; } = true;

    public static Configuration Load(IDalamudPluginInterface pluginInterface)
    {
        Configuration config;
        try
        {
            config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        }
        catch (Exception e)
        {
            Services.Log.Warning(e, "Culprit configuration could not be read, using defaults");
            config = new Configuration();
        }

        config.IgnoredPlugins ??= [];

        if (config.Version < 2 && config.StallMs == 20)
        {
            config.StallMs = 40;
        }

        config.Version = 2;
        config.Clamp();

        return config;
    }

    public void Clamp()
    {
        this.StallMs = Math.Clamp(this.StallMs, 5, 500);
        this.SustainedMs = Math.Clamp(this.SustainedMs, 0.5, 50);
        this.SustainedWindowSeconds = Math.Clamp(this.SustainedWindowSeconds, 1, 60);
        this.ErrorCount = Math.Clamp(this.ErrorCount, 1, 100);
        this.ErrorWindowSeconds = Math.Clamp(this.ErrorWindowSeconds, 5, 600);
        this.UnattributedMs = Math.Clamp(this.UnattributedMs, 20, 1000);
        this.CooldownMinutes = Math.Clamp(this.CooldownMinutes, 0.1, 60);
        this.RepeatWindowMinutes = Math.Clamp(this.RepeatWindowMinutes, 1, 120);
    }

    public Thresholds ToThresholds() => new(
        this.StallMs,
        this.SustainedMs,
        this.SustainedWindowSeconds,
        this.ErrorCount,
        this.ErrorWindowSeconds,
        this.UnattributedMs);

    public AlertSettings ToAlertSettings() => new(
        TimeSpan.FromMinutes(this.CooldownMinutes),
        this.Muted,
        this.NotifyUnattributed,
        this.WarnOnFirstIncident,
        TimeSpan.FromMinutes(this.RepeatWindowMinutes));

    public void Save() => Services.PluginInterface.SavePluginConfig(this);
}
