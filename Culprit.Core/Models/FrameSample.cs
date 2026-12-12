namespace Culprit.Core.Models;

/// <summary>One plugin's cost in one frame. Zero when that source had nothing this frame.</summary>
public readonly record struct PluginTiming(string InternalName, double DrawMs, double UpdateMs);

/// <summary>Everything the engine needs about one frame. GcPauseMs is the GC pause time since the previous tick.</summary>
public readonly record struct FrameSample(DateTime Timestamp, double FrameMs, IReadOnlyList<PluginTiming> Plugins, double GcPauseMs, bool Focused = true);
