using System.Diagnostics.Tracing;

namespace EventSourceDemo;

// The three listeners the post compares. Each one turns sources on the way a
// metrics library does: Informational level, no keywords, counters every second.
// EventKeywords.None means "no filter", so the source decides what that covers.

// 1. The common pattern: everything whose name starts with "System.Runtime".
sealed class PrefixListener : EventListener
{
    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name.StartsWith("System.Runtime", StringComparison.Ordinal))
        {
            EnableEvents(source, EventLevel.Informational, EventKeywords.None,
                new Dictionary<string, string?> { ["EventCounterIntervalSec"] = "1" });
        }
    }
}

// 2. The fix: a fixed list of exact names. A new source in a new runtime stays off.
sealed class ExactNameListener : EventListener
{
    // Static, so it's ready even when the base constructor calls
    // OnEventSourceCreated before this class's constructor body runs.
    static readonly HashSet<string> Wanted = ["System.Runtime"];

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (Wanted.Contains(source.Name))
        {
            EnableEvents(source, EventLevel.Informational, EventKeywords.None,
                new Dictionary<string, string?> { ["EventCounterIntervalSec"] = "1" });
        }
    }
}

// 3. The smaller fix: keep the prefix, skip the profiler source by name.
sealed class PrefixSkipProfilerListener : EventListener
{
    const string Profiler = "System.Runtime.CompilerServices.AsyncProfilerEventSource";

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name.StartsWith("System.Runtime", StringComparison.Ordinal)
            && source.Name != Profiler)
        {
            EnableEvents(source, EventLevel.Informational, EventKeywords.None,
                new Dictionary<string, string?> { ["EventCounterIntervalSec"] = "1" });
        }
    }
}

// 4. The workaround from the issue thread: keep the profiler source on, but with
// an explicit keyword mask that leaves out ResumeStateMachineAsyncCallstack (0x8000).
// Not in the post; the README lists it.
sealed class PrefixMaskListener : EventListener
{
    const string Profiler = "System.Runtime.CompilerServices.AsyncProfilerEventSource";
    const EventKeywords AllAsyncButCallstacks = (EventKeywords)(0x3FFFF & ~0x8000);

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (!source.Name.StartsWith("System.Runtime", StringComparison.Ordinal))
            return;

        var keywords = source.Name == Profiler ? AllAsyncButCallstacks : EventKeywords.None;
        EnableEvents(source, EventLevel.Informational, keywords,
            new Dictionary<string, string?> { ["EventCounterIntervalSec"] = "1" });
    }
}

static class Listeners
{
    public const string ProfilerName = "System.Runtime.CompilerServices.AsyncProfilerEventSource";

    public static readonly string[] Names = ["none", "prefix", "exact", "prefix-skip", "prefix-mask"];

    public static IDisposable? Create(string name) => name switch
    {
        "none" => null,
        "prefix" => new PrefixListener(),
        "exact" => new ExactNameListener(),
        "prefix-skip" => new PrefixSkipProfilerListener(),
        "prefix-mask" => new PrefixMaskListener(),
        _ => throw new ArgumentException($"unknown listener '{name}', use one of: {string.Join(", ", Names)}"),
    };
}
