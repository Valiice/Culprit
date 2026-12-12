namespace Culprit.Core.Gc;

public static class Megabytes
{
    private const double BytesPerMegabyte = 1024 * 1024;

    public static double From(long bytes) => bytes / BytesPerMegabyte;

    public static double PerSecond(long bytes, double seconds) => Math.Round(From(bytes) / seconds, 2);
}
