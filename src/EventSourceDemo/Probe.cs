using System.Diagnostics.Tracing;
using System.Reflection;

namespace EventSourceDemo;

// Prints every EventSource in the process and whether any listener turned it on.
// EventSource.GetSources() and IsEnabled() are public API and work for any
// listener, including one inside a library. Level and keywords have no public
// getter, so they are read from EventSource's private fields (demo only).
static class Probe
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly FieldInfo? LevelField = typeof(EventSource).GetField("m_level", Private);
    static readonly FieldInfo? KeywordsField = typeof(EventSource).GetField("m_matchAnyKeyword", Private);

    public static void PrintSources(TextWriter w)
    {
        foreach (var source in EventSource.GetSources().OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            if (!source.IsEnabled())
            {
                w.WriteLine($"off  {source.Name}");
                continue;
            }

            var level = LevelField?.GetValue(source);
            var keywords = KeywordsField?.GetValue(source) is EventKeywords k ? $"0x{(long)k:X}" : "?";
            w.WriteLine($"ON   {source.Name}  level={level} keywords={keywords}");
        }

        // What the async profiler itself ended up with, read from CoreLib's
        // internal config (exists on .NET 11 only).
        var active = ProfilerActiveKeywords();
        if (active is { } a)
        {
            bool callstacks = ((long)a & 0x8000) != 0;
            w.WriteLine($"profiler-active-keywords=0x{(long)a:X} callstack-walk(0x8000)={(callstacks ? "on" : "off")}");
        }
        else
        {
            w.WriteLine("profiler-active-keywords=n/a (no AsyncProfiler in this runtime)");
        }
    }

    public static EventKeywords? ProfilerActiveKeywords()
    {
        var config = typeof(object).Assembly.GetType("System.Runtime.CompilerServices.AsyncProfiler+Config");
        var prop = config?.GetProperty("ActiveEventKeywords", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        return prop?.GetValue(null) as EventKeywords?;
    }
}
