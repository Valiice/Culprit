namespace Culprit.Core.Detection;

public sealed class FrameBaseline
{
    public const double SlowFrameMs = 20;
    private const double SpikeFactor = 2;
    private const double Smoothing = 0.05;

    public double AverageMs { get; private set; }

    public bool IsWorthTracing(double frameMs, bool everySlowFrame) =>
        frameMs > SlowFrameMs && (everySlowFrame || frameMs > this.AverageMs * SpikeFactor);

    public void Add(double frameMs)
    {
        var average = this.AverageMs;

        // Spikes are clamped so one long frame does not raise the baseline and hide the next.
        this.AverageMs = average == 0 ? frameMs : average + ((Math.Min(frameMs, average * SpikeFactor) - average) * Smoothing);
    }
}
