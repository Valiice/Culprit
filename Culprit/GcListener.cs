using System.Diagnostics.Tracing;
using System.Globalization;
using Culprit.Core.Gc;

namespace Culprit;

internal sealed class GcListener : EventListener
{
    private const string RuntimeSource = "Microsoft-Windows-DotNETRuntime";
    private const EventKeywords GcKeyword = (EventKeywords)0x1;
    private const int TopTypes = 6;
    private const int InducedReason = 1;

    private static readonly string[] GcTypes = ["NonConcurrent", "Background", "Foreground"];

    private readonly Lock gate = new();
    private readonly AllocationTally tally = new();
    private readonly AllocationTally window = new();
    private readonly Dictionary<long, long> threadBytes = [];
    private int gen0Since;

    public (IReadOnlyList<(string Type, long Bytes)> Types, IReadOnlyList<(long Thread, long Bytes)> Threads) TakeWindow()
    {
        lock (this.gate)
        {
            var threads = this.threadBytes.Select(kv => (kv.Key, kv.Value)).ToList();
            this.threadBytes.Clear();
            return (this.window.TakeTop(int.MaxValue), threads);
        }
    }

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == RuntimeSource)
        {
            // Verbose is what turns on GCAllocationTick, one event per ~100 KB allocated.
            this.EnableEvents(eventSource, EventLevel.Verbose, GcKeyword);
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        try
        {
            switch (e.EventName)
            {
                case "GCAllocationTick_V4" or "GCAllocationTick_V3" or "GCAllocationTick_V2":
                    this.OnAllocation(e);
                    break;
                case "GCStart_V2" or "GCStart_V1" or "GCStart":
                    this.OnGcStart(e);
                    break;
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Error(ex, "GC listener");
        }
    }

    private void OnAllocation(EventWrittenEventArgs e)
    {
        var type = Payload(e, "TypeName") as string ?? "?";
        var amount = Convert.ToInt64(Payload(e, "AllocationAmount64") ?? Payload(e, "AllocationAmount") ?? 0L, CultureInfo.InvariantCulture);
        lock (this.gate)
        {
            this.tally.Add(type, amount);
            this.window.Add(type, amount);
            this.threadBytes[e.OSThreadId] = this.threadBytes.GetValueOrDefault(e.OSThreadId) + amount;
        }
    }

    private void OnGcStart(EventWrittenEventArgs e)
    {
        var depth = Convert.ToInt32(Payload(e, "Depth") ?? 0, CultureInfo.InvariantCulture);
        var reason = Convert.ToInt32(Payload(e, "Reason") ?? 0, CultureInfo.InvariantCulture);
        var gcType = Convert.ToInt32(Payload(e, "Type") ?? 0, CultureInfo.InvariantCulture);
        string top;
        int gen0;
        lock (this.gate)
        {
            if (depth == 0 && reason != InducedReason)
            {
                this.gen0Since++;
                return;
            }

            gen0 = this.gen0Since;
            this.gen0Since = 0;
            top = AllocationTally.Format(this.tally.TakeTop(TopTypes));
        }

        var kind = gcType >= 0 && gcType < GcTypes.Length ? GcTypes[gcType] : gcType.ToString(CultureInfo.InvariantCulture);
        Diagnostics.Event($"GC gen{depth} reason={AllocationTally.ReasonName(reason)} kind={kind} gen0Since={gen0} thread={e.OSThreadId} topAllocSince=[{top}]");
    }

    private static object? Payload(EventWrittenEventArgs e, string name)
    {
        var index = e.PayloadNames?.IndexOf(name) ?? -1;
        return index >= 0 && e.Payload is { } payload ? payload[index] : null;
    }
}
