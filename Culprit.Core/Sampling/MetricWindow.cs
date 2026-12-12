namespace Culprit.Core.Sampling;

public readonly record struct MetricSummary(int Frames, double Average, double P50, double P95, double Max);

public sealed class MetricWindow(int capacity)
{
    private readonly double[] values = new double[capacity];
    private int count;

    public void Add(double value)
    {
        if (this.count < this.values.Length)
        {
            this.values[this.count++] = value;
        }
    }

    public MetricSummary SummarizeAndReset()
    {
        if (this.count == 0)
        {
            return default;
        }

        var sorted = this.values.AsSpan(0, this.count).ToArray();
        Array.Sort(sorted);
        var total = 0.0;
        foreach (var v in sorted)
        {
            total += v;
        }

        var summary = new MetricSummary(this.count, total / this.count, Percentile(sorted, 0.5), Percentile(sorted, 0.95), sorted[^1]);
        this.count = 0;
        return summary;
    }

    private static double Percentile(double[] sorted, double fraction) =>
        sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * fraction) - 1)];
}
