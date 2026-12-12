using System.Globalization;

namespace Culprit.Core.Gc;

public static class ThreadLabel
{
    public static string Of(long threadId, long mainThreadId, string? description) =>
        threadId == mainThreadId ? "main"
        : string.IsNullOrWhiteSpace(description) ? string.Create(CultureInfo.InvariantCulture, $"thread {threadId}")
        : string.Create(CultureInfo.InvariantCulture, $"{description.Trim()} ({threadId})");
}
